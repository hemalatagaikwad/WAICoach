using Microsoft.EntityFrameworkCore;
using WaiCoach.Api.Data;
using WaiCoach.Api.Options;
using WaiCoach.Api.Services;
using WaiCoach.Api.Services.Knowledge;

var builder = WebApplication.CreateBuilder(args);

builder.Configuration.AddJsonFile(
    $"appsettings.{builder.Environment.EnvironmentName}.local.json",
    optional: true,
    reloadOnChange: true);

builder.Services.AddControllers()
    .AddJsonOptions(options =>
    {
        options.JsonSerializerOptions.PropertyNamingPolicy = System.Text.Json.JsonNamingPolicy.CamelCase;
        options.JsonSerializerOptions.PropertyNameCaseInsensitive = true;
    });
builder.Services.AddEndpointsApiExplorer();
builder.Services.AddSwaggerGen();

builder.Services.Configure<AppOptions>(builder.Configuration.GetSection(AppOptions.SectionName));
builder.Services.Configure<OpenRouterOptions>(builder.Configuration.GetSection(OpenRouterOptions.SectionName));
builder.Services.Configure<AzureOpenAIOptions>(builder.Configuration.GetSection(AzureOpenAIOptions.SectionName));
builder.Services.Configure<AzureSpeechOptions>(builder.Configuration.GetSection(AzureSpeechOptions.SectionName));
builder.Services.Configure<MicrosoftGraphOptions>(builder.Configuration.GetSection(MicrosoftGraphOptions.SectionName));
builder.Services.Configure<AzureCommunicationOptions>(builder.Configuration.GetSection(AzureCommunicationOptions.SectionName));
builder.Services.Configure<TeamsBotNotificationOptions>(
    builder.Configuration.GetSection(TeamsBotNotificationOptions.SectionName));
builder.Services.Configure<LiveMediaWorkerOptions>(
    builder.Configuration.GetSection(LiveMediaWorkerOptions.SectionName));
builder.Services.Configure<RagOptions>(builder.Configuration.GetSection(RagOptions.SectionName));
builder.Services.Configure<AzureSearchOptions>(builder.Configuration.GetSection(AzureSearchOptions.SectionName));

builder.Services.AddDbContext<WaiCoachDbContext>(options =>
    options.UseSqlServer(builder.Configuration.GetConnectionString("DefaultConnection")));

builder.Services.AddHttpClient("AzureSpeech", client =>
{
    client.Timeout = TimeSpan.FromSeconds(12);
});
builder.Services.AddSingleton<ISpeechService, AzureSpeechService>();
builder.Services.AddSingleton<IScenarioVoiceResolver, ScenarioVoiceResolver>();
builder.Services.AddSingleton<CallAudioCache>();
builder.Services.AddSingleton<IMeetingVoiceCallService, MeetingVoiceCallService>();
builder.Services.AddSingleton<IMeetingJoinGate, MeetingJoinGate>();
builder.Services.AddHostedService<MeetingCallJoinWorker>();
builder.Services.AddScoped<IPracticeSessionService, PracticeSessionService>();
builder.Services.AddHttpClient<IGraphCalendarService, GraphCalendarService>(client =>
{
    client.Timeout = TimeSpan.FromSeconds(30);
});
builder.Services.AddHttpClient<ITeamsFeedbackNotifier, TeamsFeedbackNotifier>(client =>
{
    client.Timeout = TimeSpan.FromSeconds(15);
});
builder.Services.AddScoped<ITeamsMeetingChatNotifier, TeamsMeetingChatNotifier>();
builder.Services.AddScoped<IPostMeetingFeedbackNotifier, PostMeetingFeedbackNotifier>();
builder.Services.AddHttpClient<ILiveMediaWorkerNotifier, LiveMediaWorkerNotifier>(client =>
{
    client.Timeout = TimeSpan.FromSeconds(30);
});
builder.Services.AddHttpClient("LiveMediaWorkerProxy", client =>
{
    client.Timeout = TimeSpan.FromSeconds(30);
});

builder.Services.AddHttpClient<IConversationAiService, ConversationAiService>(client =>
{
    client.Timeout = TimeSpan.FromSeconds(60);
});
builder.Services.AddHttpClient<IFeedbackAiService, FeedbackAiService>(client =>
{
    client.Timeout = TimeSpan.FromSeconds(90);
});
builder.Services.AddHttpClient<IEmbeddingService, AzureOpenAIEmbeddingService>(client =>
{
    client.Timeout = TimeSpan.FromSeconds(60);
});
builder.Services.AddSingleton<IKnowledgeSearchService, AzureAiSearchClient>();
builder.Services.AddScoped<IKnowledgeRetrievalService, KnowledgeRetrievalService>();
builder.Services.AddScoped<IKnowledgeIngestionService, KnowledgeIngestionService>();

builder.Services.AddCors(options =>
{
    options.AddPolicy("Frontend", policy =>
    {
        policy.SetIsOriginAllowed(IsAllowedFrontendOrigin)
            .AllowAnyHeader()
            .AllowAnyMethod();
    });
});

var app = builder.Build();

using (var scope = app.Services.CreateScope())
{
    var logger = scope.ServiceProvider.GetRequiredService<ILoggerFactory>().CreateLogger("Startup");
    var db = scope.ServiceProvider.GetRequiredService<WaiCoachDbContext>();
    try
    {
        db.Database.Migrate();
    }
    catch (Exception ex)
    {
        logger.LogError(
            ex,
            "Database migration failed. Start SQL Server/LocalDB and verify ConnectionStrings:DefaultConnection.");
        throw new InvalidOperationException(
            "Unable to connect/migrate WaiCoachDb. Ensure SQL Server is running, then restart the API.",
            ex);
    }
}

if (app.Environment.IsDevelopment())
{
    app.UseSwagger();
    app.UseSwaggerUI();
}
else
{
    app.UseHttpsRedirection();
}

app.UseCors("Frontend");
app.UseWebSockets();
app.Map("/api/calls/media", async context =>
{
    var voiceCalls = context.RequestServices.GetRequiredService<IMeetingVoiceCallService>();
    await CallMediaWebSocketHandler.AcceptAsync(context, voiceCalls);
});
app.MapControllers();

app.Run();

static bool IsAllowedFrontendOrigin(string? origin)
{
    if (string.IsNullOrWhiteSpace(origin))
    {
        return false;
    }

    if (!Uri.TryCreate(origin, UriKind.Absolute, out var uri))
    {
        return false;
    }

    if (uri.Host is "localhost" or "127.0.0.1")
    {
        return true;
    }

    return uri.Host.EndsWith(".ngrok-free.dev", StringComparison.OrdinalIgnoreCase)
        || uri.Host.EndsWith(".ngrok.app", StringComparison.OrdinalIgnoreCase)
        || uri.Host.EndsWith(".ngrok.io", StringComparison.OrdinalIgnoreCase)
        || uri.Host.EndsWith(".devtunnels.ms", StringComparison.OrdinalIgnoreCase);
}
