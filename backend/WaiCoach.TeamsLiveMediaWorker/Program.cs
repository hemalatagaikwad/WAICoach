using WaiCoach.TeamsLiveMediaWorker.Clients;
using WaiCoach.TeamsLiveMediaWorker.Configuration;
using WaiCoach.TeamsLiveMediaWorker.Services;

var builder = WebApplication.CreateBuilder(args);
var env = builder.Environment.EnvironmentName;

AddLocalSettings(builder.Configuration, builder.Environment);

foreach (var extra in DiscoverApiLocalSettings(builder.Environment.ContentRootPath, env))
{
    builder.Configuration.AddJsonFile(extra, optional: true, reloadOnChange: true);
}

LiveMediaConfiguration.ApplyEnvironmentAliases(builder.Configuration);

builder.Services.Configure<TeamsMediaOptions>(
    builder.Configuration.GetSection(TeamsMediaOptions.SectionName));
builder.Services.Configure<AzureSpeechOptions>(
    builder.Configuration.GetSection(AzureSpeechOptions.SectionName));
builder.Services.Configure<MicrosoftGraphOptions>(
    builder.Configuration.GetSection(MicrosoftGraphOptions.SectionName));

builder.Services.AddHttpClient<WaiCoachApiClient>();
builder.Services.AddSingleton<AudioProcessor>();
builder.Services.AddSingleton<TextToSpeechService>();
builder.Services.AddSingleton<ITextToSpeechService>(sp => sp.GetRequiredService<TextToSpeechService>());
builder.Services.AddSingleton<SpeechToTextService>();
builder.Services.AddSingleton<ISpeechSessionFactory, StreamingSpeechSessionFactory>();
builder.Services.AddSingleton<LiveConversationHost>();
builder.Services.AddSingleton<ILiveConversation>(sp => sp.GetRequiredService<LiveConversationHost>());
builder.Services.AddSingleton<TeamsMediaService>();
builder.Services.AddSingleton<ITeamsAudioTransport>(sp => sp.GetRequiredService<TeamsMediaService>());
builder.Services.AddSingleton<IGraphNotificationSigningKeySource, OpenIdConnectSigningKeySource>();
builder.Services.AddSingleton<GraphNotificationJwtValidator>();
builder.Services.AddSingleton<TeamsCallService>();
builder.Services.AddSingleton<LiveAudioPipeline>();
builder.Services.AddSingleton<LiveTurnLoop>();
builder.Services.AddSingleton<LiveJoinQueue>();
builder.Services.AddHostedService<Worker>();

var app = builder.Build();

app.MapPost("/internal/join/{meetingId:guid}", async (
    Guid meetingId,
    LiveJoinQueue queue,
    CancellationToken cancellationToken) =>
{
    await queue.EnqueueAsync(meetingId, cancellationToken);
    return Results.Accepted();
});

app.MapGet("/health", () => Results.Ok(new { status = "ok" }));

MapCallingCallback(app);

app.Run();

static void MapCallingCallback(WebApplication app)
{
    var configured = app.Configuration[$"{TeamsMediaOptions.SectionName}:NotificationUrl"];
    var paths = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "/api/calling" };
    if (Uri.TryCreate(configured, UriKind.Absolute, out var uri)
        && !string.IsNullOrWhiteSpace(uri.AbsolutePath)
        && uri.AbsolutePath != "/")
    {
        paths.Add(uri.AbsolutePath.TrimEnd('/'));
    }

    async Task HandleAsync(
        HttpContext context,
        TeamsCallService calls,
        GraphNotificationJwtValidator jwtValidator)
    {
        try
        {
            using var request = await GraphHttpAdapter.ToRequestMessageAsync(context.Request);
            var validation = await jwtValidator.ValidateAuthorizationHeaderAsync(request, context.RequestAborted);
            if (!validation.IsValid)
            {
                context.Response.StatusCode = StatusCodes.Status401Unauthorized;
                return;
            }

            using var response = await calls.ProcessNotificationAsync(request);
            await GraphHttpAdapter.WriteResponseAsync(context, response);
        }
        catch (Exception ex)
        {
            var logger = context.RequestServices.GetRequiredService<ILoggerFactory>()
                .CreateLogger("GraphCallingCallback");
            logger.LogError(ex, "Graph calling notification failed.");
            context.Response.StatusCode = StatusCodes.Status500InternalServerError;
        }
    }

    foreach (var path in paths)
    {
        app.MapMethods(path, [HttpMethods.Get, HttpMethods.Post], HandleAsync);
        app.MapMethods(path + "/{**rest}", [HttpMethods.Get, HttpMethods.Post], HandleAsync);
    }
}

static void AddLocalSettings(ConfigurationManager configuration, IHostEnvironment environment)
{
    var names = new[]
    {
        "appsettings.local.json",
        $"appsettings.{environment.EnvironmentName}.local.json",
        "appsettings.Development.local.json"
    };
    var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
    foreach (var dir in new[] { environment.ContentRootPath, AppContext.BaseDirectory })
    {
        foreach (var name in names)
        {
            var path = Path.GetFullPath(Path.Combine(dir, name));
            if (seen.Add(path))
            {
                configuration.AddJsonFile(path, optional: true, reloadOnChange: true);
            }
        }
    }
}

static IEnumerable<string> DiscoverApiLocalSettings(string contentRoot, string env)
{
    var name = $"appsettings.{env}.local.json";
    var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
    foreach (var start in new[] { contentRoot, AppContext.BaseDirectory })
    {
        var dir = new DirectoryInfo(Path.GetFullPath(start));
        for (var i = 0; i < 6 && dir is not null; i++, dir = dir.Parent)
        {
            var candidate = Path.Combine(dir.FullName, "WaiCoach.Api", name);
            if (seen.Add(candidate) && File.Exists(candidate))
            {
                yield return candidate;
            }
        }
    }
}

public partial class Program;
