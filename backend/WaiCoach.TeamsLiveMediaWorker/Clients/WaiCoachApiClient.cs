using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.Extensions.Options;
using WaiCoach.TeamsLiveMediaWorker.Configuration;
using WaiCoach.TeamsLiveMediaWorker.Models;

namespace WaiCoach.TeamsLiveMediaWorker.Clients;

public sealed class WaiCoachApiClient
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase
    };

    private readonly HttpClient _httpClient;
    private readonly ILogger<WaiCoachApiClient> _logger;

    public WaiCoachApiClient(
        HttpClient httpClient,
        IOptions<TeamsMediaOptions> options,
        ILogger<WaiCoachApiClient> logger)
    {
        _httpClient = httpClient;
        _logger = logger;

        var baseUrl = options.Value.ApiBaseUrl?.Trim();
        if (string.IsNullOrWhiteSpace(baseUrl))
        {
            throw new InvalidOperationException("TeamsMedia:ApiBaseUrl is required.");
        }

        _httpClient.BaseAddress = new Uri(baseUrl.TrimEnd('/') + "/");
        _httpClient.Timeout = TimeSpan.FromSeconds(Math.Clamp(options.Value.RequestTimeoutSeconds, 15, 180));
        _httpClient.DefaultRequestHeaders.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
        _httpClient.DefaultRequestHeaders.TryAddWithoutValidation("ngrok-skip-browser-warning", "1");
    }

    public async Task<bool> PingAsync(CancellationToken cancellationToken = default)
    {
        try
        {
            using var response = await _httpClient.GetAsync("api/meetings", cancellationToken);
            if (response.IsSuccessStatusCode)
            {
                _logger.LogInformation(
                    "Connected to WaiCoach.Api at {BaseAddress} (GET /api/meetings → {Status})",
                    _httpClient.BaseAddress,
                    (int)response.StatusCode);
                return true;
            }

            _logger.LogWarning(
                "WaiCoach.Api responded from {BaseAddress} with HTTP {Status} for GET /api/meetings",
                _httpClient.BaseAddress,
                (int)response.StatusCode);
            return false;
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException)
        {
            _logger.LogWarning(
                ex,
                "Could not reach WaiCoach.Api at {BaseAddress}. Start the API, then restart this worker.",
                _httpClient.BaseAddress);
            return false;
        }
    }

    public async Task<Guid?> GetFirstScenarioIdAsync(CancellationToken cancellationToken = default)
    {
        var scenarios = await _httpClient.GetFromJsonAsync<List<ScenarioRef>>(
            "api/scenarios",
            JsonOptions,
            cancellationToken);
        return scenarios?.FirstOrDefault()?.Id;
    }

    public async Task<Guid> CreateSessionAsync(
        Guid scenarioId,
        Guid? userId,
        CancellationToken cancellationToken = default)
    {
        using var response = await _httpClient.PostAsJsonAsync(
            "api/sessions",
            new { scenarioId, userId },
            JsonOptions,
            cancellationToken);
        var body = await response.Content.ReadAsStringAsync(cancellationToken);
        if (!response.IsSuccessStatusCode)
        {
            throw new InvalidOperationException($"Create session failed ({(int)response.StatusCode}): {body}");
        }

        var session = JsonSerializer.Deserialize<SessionRef>(body, JsonOptions)
            ?? throw new InvalidOperationException("Create session returned an empty body.");
        return session.Id;
    }

    public async Task<ConversationTurnResult> SendLearnerMessageAsync(
        Guid sessionId,
        string message,
        CancellationToken cancellationToken = default)
    {
        using var response = await _httpClient.PostAsJsonAsync(
            $"api/sessions/{sessionId}/messages?skipTeamsSpeak=true&spokenTurn=true",
            new { message },
            JsonOptions,
            cancellationToken);
        var body = await response.Content.ReadAsStringAsync(cancellationToken);
        if (!response.IsSuccessStatusCode)
        {
            throw new InvalidOperationException($"Send message failed ({(int)response.StatusCode}): {body}");
        }

        var turn = JsonSerializer.Deserialize<SendMessageRef>(body, JsonOptions)
            ?? throw new InvalidOperationException("Send message returned an empty body.");

        return new ConversationTurnResult
        {
            SessionId = sessionId,
            UserText = turn.UserMessage?.Message ?? message,
            AiText = turn.AiMessage?.Message ?? string.Empty,
            EndsInterview = turn.EndsInterview
        };
    }

    public async Task<MeetingRef?> GetMeetingAsync(Guid meetingId, CancellationToken cancellationToken = default)
    {
        return await _httpClient.GetFromJsonAsync<MeetingRef>(
            $"api/meetings/{meetingId}",
            JsonOptions,
            cancellationToken);
    }

    public async Task<MeetingRef> JoinLiveAsync(Guid meetingId, CancellationToken cancellationToken = default)
    {
        using var response = await _httpClient.PostAsJsonAsync(
            $"api/meetings/{meetingId}/join-live",
            new { },
            JsonOptions,
            cancellationToken);
        var body = await response.Content.ReadAsStringAsync(cancellationToken);
        if (!response.IsSuccessStatusCode)
        {
            throw new InvalidOperationException($"Join live failed ({(int)response.StatusCode}): {body}");
        }

        return JsonSerializer.Deserialize<MeetingRef>(body, JsonOptions)
            ?? throw new InvalidOperationException("Join live returned an empty body.");
    }

    public async Task<SessionSnapshot?> GetSessionAsync(Guid sessionId, CancellationToken cancellationToken = default)
    {
        return await _httpClient.GetFromJsonAsync<SessionSnapshot>(
            $"api/sessions/{sessionId}",
            JsonOptions,
            cancellationToken);
    }

    public async Task<FeedbackSnapshot> CompleteSessionAsync(
        Guid sessionId,
        CancellationToken cancellationToken = default)
    {
        using var response = await _httpClient.PostAsync(
            $"api/sessions/{sessionId}/complete",
            content: null,
            cancellationToken);
        var body = await response.Content.ReadAsStringAsync(cancellationToken);
        if (!response.IsSuccessStatusCode)
        {
            throw new InvalidOperationException($"Complete session failed ({(int)response.StatusCode}): {body}");
        }

        return JsonSerializer.Deserialize<FeedbackSnapshot>(body, JsonOptions)
            ?? throw new InvalidOperationException("Complete session returned an empty body.");
    }

    public async Task CompleteMeetingAsync(Guid meetingId, CancellationToken cancellationToken = default)
    {
        using var response = await _httpClient.PostAsync(
            $"api/meetings/{meetingId}/complete",
            content: null,
            cancellationToken);
        var body = await response.Content.ReadAsStringAsync(cancellationToken);
        if (!response.IsSuccessStatusCode)
        {
            throw new InvalidOperationException($"Complete meeting failed ({(int)response.StatusCode}): {body}");
        }
    }

    public async Task<FeedbackSnapshot?> GetFeedbackAsync(
        Guid sessionId,
        CancellationToken cancellationToken = default)
    {
        using var response = await _httpClient.GetAsync(
            $"api/sessions/{sessionId}/feedback",
            cancellationToken);
        if (response.StatusCode == System.Net.HttpStatusCode.NotFound)
        {
            return null;
        }

        response.EnsureSuccessStatusCode();
        return await response.Content.ReadFromJsonAsync<FeedbackSnapshot>(JsonOptions, cancellationToken);
    }

    public async Task ConnectAiAsync(Guid meetingId, CancellationToken cancellationToken = default)
    {
        using var response = await _httpClient.PostAsJsonAsync(
            $"api/meetings/{meetingId}/connect-ai",
            new { },
            JsonOptions,
            cancellationToken);
        var body = await response.Content.ReadAsStringAsync(cancellationToken);
        if (!response.IsSuccessStatusCode)
        {
            throw new InvalidOperationException($"Add AI failed ({(int)response.StatusCode}): {body}");
        }
    }

    public sealed class MeetingRef
    {
        public Guid Id { get; set; }
        public Guid? SessionId { get; set; }
        public string? PracticeType { get; set; }
        public DateTime? ScheduledEndAt { get; set; }
        public string? JoinUrl { get; set; }
        public string? AcsCallConnectionId { get; set; }
    }

    private sealed class ScenarioRef
    {
        public Guid Id { get; set; }
    }

    private sealed class SessionRef
    {
        public Guid Id { get; set; }
    }

    private sealed class SendMessageRef
    {
        public MessageRef? UserMessage { get; set; }
        public MessageRef? AiMessage { get; set; }
        public bool EndsInterview { get; set; }
    }

    private sealed class MessageRef
    {
        public string Message { get; set; } = string.Empty;
    }
}
