using WaiCoach.TeamsLiveMediaWorker.Clients;
using WaiCoach.TeamsLiveMediaWorker.Configuration;
using WaiCoach.TeamsLiveMediaWorker.Services;

var builder = WebApplication.CreateBuilder(args);
var env = builder.Environment.EnvironmentName;

builder.Configuration.AddJsonFile(
    $"appsettings.{env}.local.json",
    optional: true,
    reloadOnChange: true);

foreach (var extra in DiscoverApiLocalSettings(builder.Environment.ContentRootPath, env))
{
    builder.Configuration.AddJsonFile(extra, optional: true, reloadOnChange: true);
}

builder.Services.Configure<TeamsMediaOptions>(
    builder.Configuration.GetSection(TeamsMediaOptions.SectionName));
builder.Services.Configure<AzureSpeechOptions>(
    builder.Configuration.GetSection(AzureSpeechOptions.SectionName));
builder.Services.Configure<MicrosoftGraphOptions>(
    builder.Configuration.GetSection(MicrosoftGraphOptions.SectionName));

builder.Services.AddHttpClient<WaiCoachApiClient>();
builder.Services.AddSingleton<AudioProcessor>();
builder.Services.AddSingleton<TextToSpeechService>();
builder.Services.AddSingleton<SpeechToTextService>();
builder.Services.AddSingleton<LiveConversationHost>();
builder.Services.AddSingleton<TeamsMediaService>();
builder.Services.AddSingleton<TeamsCallService>();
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

app.Run();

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
