using System.Net;
using System.Security.Cryptography.X509Certificates;
using Microsoft.Extensions.Options;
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

builder.WebHost.ConfigureKestrel((context, options) =>
{
    if (!context.Configuration.GetValue($"{TeamsMediaOptions.SectionName}:EnableLiveTeamsMedia", false))
    {
        return;
    }

    // ConfigureKestrel replaces launchSettings URLs, so HTTP 5290 must be bound here
    // or Join live notify /health on 5290 never listen.
    options.Listen(IPAddress.Any, 5290);
    TryListenForGraphCallbacks(context, options);
});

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
builder.Services.AddSingleton<TeamsMediaHostValidator>();
builder.Services.AddSingleton(sp => new LiveAudioPipeline(
    sp.GetRequiredService<ISpeechSessionFactory>(),
    sp.GetRequiredService<ITextToSpeechService>(),
    sp.GetRequiredService<ILiveConversation>(),
    sp.GetRequiredService<IOptions<TeamsMediaOptions>>(),
    sp.GetRequiredService<ILogger<LiveAudioPipeline>>(),
    hangUp: () => sp.GetRequiredService<TeamsCallService>().HangUpAsync()));
builder.Services.AddSingleton<LiveTurnLoop>();
builder.Services.AddSingleton<LiveJoinQueue>();
builder.Services.AddHostedService<Worker>();

var app = builder.Build();

app.MapPost("/internal/join/{meetingId:guid}", (
    Guid meetingId,
    LiveJoinQueue queue,
    TeamsCallService calls) =>
{
    if (!queue.TryEnqueue(meetingId))
    {
        return Results.Conflict(new
        {
            message = "Join live is already in progress for this meeting."
        });
    }

    calls.BeginJoin(meetingId);
    return Results.Accepted();
});

app.MapGet("/health", () => Results.Ok(new { status = "ok" }));

app.MapGet("/health/ready", (TeamsCallService calls, TeamsMediaHostValidator validator) =>
{
    var issues = validator.Validate();
    var ready = calls.IsLiveMediaConfigured && calls.IsMediaClientReady;
    var body = new
    {
        status = ready ? "ready" : "not-ready",
        configured = calls.IsLiveMediaConfigured,
        mediaClientReady = calls.IsMediaClientReady,
        preflightIssues = issues
    };
    return ready ? Results.Ok(body) : Results.Json(body, statusCode: StatusCodes.Status503ServiceUnavailable);
});

app.MapGet("/internal/media-status", (TeamsCallService calls, TeamsMediaService media, TeamsMediaHostValidator validator) =>
{
    var config = calls.DescribeLiveMediaConfig();
    var preflight = validator.Validate();
    return Results.Ok(new
    {
        configured = calls.IsLiveMediaConfigured,
        mediaClientReady = calls.IsMediaClientReady,
        meetingId = calls.ActiveMeetingId,
        lastMeetingId = calls.LastJoinMeetingId,
        attached = media.HasLiveSocket,
        established = calls.IsCallEstablished,
        joining = calls.IsJoinInProgress,
        joinFinished = calls.IsJoinFinished,
        lastCallState = calls.LastCallState,
        lastCallId = calls.LastCallId,
        lastTerminateReason = calls.LastTerminateReason,
        learnerCameraOn = media.LearnerCameraOn,
        learnerCameraParticipantId = media.LearnerCameraParticipantId,
        videoFramesReceived = media.VideoFramesReceived,
        coachPortraitStyle = media.CoachPortraitStyle,
        coachSpeaking = media.CoachSpeaking,
        coachVideoSending = media.IsVideoSendActive,
        preflightIssues = preflight,
        config
    });
});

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

static void TryListenForGraphCallbacks(WebHostBuilderContext context, Microsoft.AspNetCore.Server.Kestrel.Core.KestrelServerOptions options)
{
    var enabled = context.Configuration.GetValue($"{TeamsMediaOptions.SectionName}:EnableLiveTeamsMedia", false);
    var httpsPort = context.Configuration.GetValue($"{TeamsMediaOptions.SectionName}:HttpsListenPort", 0);
    var thumb = context.Configuration[$"{TeamsMediaOptions.SectionName}:CertificateThumbprint"];
    if (!enabled || httpsPort <= 0 || string.IsNullOrWhiteSpace(thumb))
    {
        return;
    }

    var cert = LoadCertificateByThumbprint(thumb);
    if (cert is null)
    {
        return;
    }

    options.Listen(IPAddress.Any, httpsPort, listen => listen.UseHttps(cert));
}

static X509Certificate2? LoadCertificateByThumbprint(string thumbprint)
{
    var thumb = thumbprint.Replace(" ", string.Empty, StringComparison.Ordinal);
    foreach (var location in new[] { StoreLocation.LocalMachine, StoreLocation.CurrentUser })
    {
        using var store = new X509Store(StoreName.My, location);
        store.Open(OpenFlags.ReadOnly);
        var found = store.Certificates.Find(X509FindType.FindByThumbprint, thumb, validOnly: false);
        if (found.Count > 0)
        {
            return found[0];
        }
    }

    return null;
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
