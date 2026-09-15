using Microsoft.Extensions.Options;
using WaiCoach.Api.Options;

namespace WaiCoach.Api.Services;

public interface ILiveMediaWorkerNotifier
{
    Task<bool> NotifyJoinAsync(Guid meetingId, CancellationToken cancellationToken = default);

    /// <summary>True when the VM worker can join with live meeting audio. Null if the worker is unreachable.</summary>
    Task<bool?> IsLiveMediaConfiguredAsync(CancellationToken cancellationToken = default);

    Task<bool> WaitUntilMediaAttachedAsync(
        Guid meetingId,
        TimeSpan timeout,
        CancellationToken cancellationToken = default);
}

public sealed class LiveMediaWorkerNotifier : ILiveMediaWorkerNotifier
{
    private readonly HttpClient _httpClient;
    private readonly LiveMediaWorkerOptions _options;
    private readonly ILogger<LiveMediaWorkerNotifier> _logger;

    public LiveMediaWorkerNotifier(
        HttpClient httpClient,
        IOptions<LiveMediaWorkerOptions> options,
        ILogger<LiveMediaWorkerNotifier> logger)
    {
        _httpClient = httpClient;
        _options = options.Value;
        _logger = logger;
        _httpClient.Timeout = TimeSpan.FromSeconds(20);
    }

    public async Task<bool> NotifyJoinAsync(Guid meetingId, CancellationToken cancellationToken = default)
    {
        var bases = _options.NotifyCandidates();
        if (bases.Count == 0)
        {
            _logger.LogWarning("LiveMediaWorker:NotifyUrl is empty. Join live cannot reach the VM worker.");
            return false;
        }

        foreach (var origin in bases)
        {
            var uri = $"{origin}/internal/join/{meetingId:D}";
            try
            {
                using var response = await _httpClient.PostAsync(uri, content: null, cancellationToken);
                var body = await response.Content.ReadAsStringAsync(cancellationToken);
                if (response.IsSuccessStatusCode)
                {
                    _logger.LogInformation(
                        "Notified TeamsLiveMediaWorker at {Origin} for meeting {MeetingId} ({Status})",
                        origin,
                        meetingId,
                        (int)response.StatusCode);
                    return true;
                }

                _logger.LogWarning(
                    "TeamsLiveMediaWorker at {Origin} returned HTTP {Status} for join {MeetingId}. Body={Body}",
                    origin,
                    (int)response.StatusCode,
                    meetingId,
                    Truncate(body));
            }
            catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException)
            {
                _logger.LogWarning(
                    ex,
                    "Could not reach TeamsLiveMediaWorker at {Origin} for meeting {MeetingId}.",
                    origin,
                    meetingId);
            }
        }

        return false;
    }

    public async Task<bool?> IsLiveMediaConfiguredAsync(CancellationToken cancellationToken = default)
    {
        var status = await ReadMediaStatusAsync(cancellationToken);
        return status?.Configured;
    }

    public async Task<bool> WaitUntilMediaAttachedAsync(
        Guid meetingId,
        TimeSpan timeout,
        CancellationToken cancellationToken = default)
    {
        var bases = _options.NotifyCandidates();
        if (bases.Count == 0)
        {
            return false;
        }

        var deadline = DateTime.UtcNow + timeout;
        while (DateTime.UtcNow < deadline)
        {
            cancellationToken.ThrowIfCancellationRequested();
            foreach (var origin in bases)
            {
                try
                {
                    var parsed = await ReadMediaStatusAsync(cancellationToken);
                    if (parsed is null)
                    {
                        break;
                    }

                    if (!parsed.Configured)
                    {
                        _logger.LogWarning(
                            "TeamsLiveMediaWorker is not configured for live meeting audio.");
                        return false;
                    }

                    var outcome = InterpretJoinPoll(parsed, meetingId);
                    if (outcome == true)
                    {
                        _logger.LogInformation(
                            "TeamsLiveMediaWorker attached live audio for meeting {MeetingId}.",
                            meetingId);
                        return true;
                    }

                    if (outcome == false)
                    {
                        _logger.LogWarning(
                            "TeamsLiveMediaWorker finished Join live for meeting {MeetingId} without an established audio socket.",
                            meetingId);
                        return false;
                    }

                    break;
                }
                catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or System.Text.Json.JsonException)
                {
                    _logger.LogDebug(ex, "Live media status poll failed.");
                }
            }

            var remaining = deadline - DateTime.UtcNow;
            if (remaining <= TimeSpan.Zero)
            {
                break;
            }

            await Task.Delay(remaining > TimeSpan.FromSeconds(2) ? TimeSpan.FromSeconds(2) : remaining, cancellationToken);
        }

        _logger.LogWarning(
            "TeamsLiveMediaWorker did not attach live audio for meeting {MeetingId} within {TimeoutSeconds}s.",
            meetingId,
            (int)timeout.TotalSeconds);
        return false;
    }

    private async Task<LiveMediaStatus?> ReadMediaStatusAsync(CancellationToken cancellationToken)
    {
        foreach (var origin in _options.NotifyCandidates())
        {
            try
            {
                using var response = await _httpClient.GetAsync($"{origin}/internal/media-status", cancellationToken);
                if (!response.IsSuccessStatusCode)
                {
                    continue;
                }

                var body = await response.Content.ReadAsStringAsync(cancellationToken);
                var parsed = ParseMediaStatus(body);
                if (parsed is not null)
                {
                    return parsed;
                }
            }
            catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or System.Text.Json.JsonException)
            {
                _logger.LogDebug(ex, "Could not read live media status from {Origin}.", origin);
            }
        }

        return null;
    }

    private static LiveMediaStatus? ParseMediaStatus(string? body)
    {
        using var json = System.Text.Json.JsonDocument.Parse(string.IsNullOrWhiteSpace(body) ? "{}" : body);
        var root = json.RootElement;
        var configured = root.TryGetProperty("configured", out var configuredEl)
            && configuredEl.ValueKind is System.Text.Json.JsonValueKind.True;
        var attached = root.TryGetProperty("attached", out var attachedEl)
            && attachedEl.ValueKind is System.Text.Json.JsonValueKind.True;
        var established = root.TryGetProperty("established", out var establishedEl)
            && establishedEl.ValueKind is System.Text.Json.JsonValueKind.True;
        var joining = root.TryGetProperty("joining", out var joiningEl)
            && joiningEl.ValueKind is System.Text.Json.JsonValueKind.True;
        var joinFinished = root.TryGetProperty("joinFinished", out var joinFinishedEl)
            && joinFinishedEl.ValueKind is System.Text.Json.JsonValueKind.True;
        Guid? meetingId = null;
        if (root.TryGetProperty("meetingId", out var meetingEl)
            && meetingEl.ValueKind == System.Text.Json.JsonValueKind.String
            && Guid.TryParse(meetingEl.GetString(), out var parsed))
        {
            meetingId = parsed;
        }

        Guid? lastMeetingId = null;
        if (root.TryGetProperty("lastMeetingId", out var lastMeetingEl)
            && lastMeetingEl.ValueKind == System.Text.Json.JsonValueKind.String
            && Guid.TryParse(lastMeetingEl.GetString(), out var parsedLast))
        {
            lastMeetingId = parsedLast;
        }

        return new LiveMediaStatus(configured, attached, established, joining, joinFinished, meetingId, lastMeetingId);
    }

    internal static bool? InterpretJoinPoll(LiveMediaStatus status, Guid meetingId)
    {
        if (status.Attached
            && status.Established
            && (status.MeetingId is null || status.MeetingId == meetingId))
        {
            return true;
        }

        var isThisMeeting = status.MeetingId == meetingId || status.LastMeetingId == meetingId;
        if (isThisMeeting && status.JoinFinished && !status.Attached && !status.Joining)
        {
            return false;
        }

        return null;
    }

    internal sealed record LiveMediaStatus(
        bool Configured,
        bool Attached,
        bool Established,
        bool Joining,
        bool JoinFinished,
        Guid? MeetingId,
        Guid? LastMeetingId);

    private static string Truncate(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return "(empty)";
        }

        var trimmed = value.Trim();
        return trimmed.Length <= 300 ? trimmed : trimmed[..297] + "...";
    }
}
