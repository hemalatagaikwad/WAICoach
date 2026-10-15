using Microsoft.Extensions.Options;
using WaiCoach.Api.Options;

namespace WaiCoach.Api.Services;

public interface ILiveMediaWorkerNotifier
{
    Task<bool> NotifyJoinAsync(Guid meetingId, CancellationToken cancellationToken = default);

    /// <summary>True when the VM worker can join with live meeting audio. Null if the worker is unreachable.</summary>
    Task<bool?> IsLiveMediaConfiguredAsync(CancellationToken cancellationToken = default);

    Task<LiveJoinWaitResult> WaitUntilMediaAttachedAsync(
        Guid meetingId,
        TimeSpan timeout,
        CancellationToken cancellationToken = default);

    Task<LiveMediaSnapshot?> GetSnapshotAsync(CancellationToken cancellationToken = default);

    Task<LiveVideoStatus?> GetLiveVideoAsync(CancellationToken cancellationToken = default);
}

public sealed record LiveJoinWaitResult(
    bool Attached,
    string? LastCallId = null,
    string? LastCallState = null,
    string? LastTerminateReason = null);

public sealed record LiveMediaSnapshot(
    bool Attached,
    bool Established,
    bool Joining,
    Guid? MeetingId,
    Guid? LastMeetingId,
    string? LastCallState);

public sealed record LiveVideoStatus(
    bool LearnerCameraOn,
    int VideoFramesReceived,
    string CoachPortraitStyle,
    bool CoachSpeaking,
    bool CoachVideoSending);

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
                if (response.IsSuccessStatusCode || response.StatusCode == System.Net.HttpStatusCode.Conflict)
                {
                    _logger.LogInformation(
                        response.StatusCode == System.Net.HttpStatusCode.Conflict
                            ? "TeamsLiveMediaWorker at {Origin} already has Join live in progress for meeting {MeetingId}."
                            : "Notified TeamsLiveMediaWorker at {Origin} for meeting {MeetingId} ({Status})",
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

    public async Task<LiveMediaSnapshot?> GetSnapshotAsync(CancellationToken cancellationToken = default)
    {
        var status = await ReadMediaStatusAsync(cancellationToken);
        return status is null
            ? null
            : new LiveMediaSnapshot(
                status.Attached,
                status.Established,
                status.Joining,
                status.MeetingId,
                status.LastMeetingId,
                status.LastCallState);
    }

    public async Task<LiveVideoStatus?> GetLiveVideoAsync(CancellationToken cancellationToken = default)
    {
        var status = await ReadMediaStatusAsync(cancellationToken);
        return status is null
            ? null
            : new LiveVideoStatus(
                status.LearnerCameraOn,
                status.VideoFramesReceived,
                string.IsNullOrWhiteSpace(status.CoachPortraitStyle) ? "neutral" : status.CoachPortraitStyle,
                status.CoachSpeaking,
                status.CoachVideoSending);
    }

    public async Task<LiveJoinWaitResult> WaitUntilMediaAttachedAsync(
        Guid meetingId,
        TimeSpan timeout,
        CancellationToken cancellationToken = default)
    {
        var bases = _options.NotifyCandidates();
        if (bases.Count == 0)
        {
            return new LiveJoinWaitResult(false);
        }

        LiveMediaStatus? lastStatus = null;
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

                    lastStatus = parsed;
                    if (!parsed.Configured)
                    {
                        _logger.LogWarning(
                            "TeamsLiveMediaWorker is not configured for live meeting audio.");
                        return new LiveJoinWaitResult(false);
                    }

                    var outcome = InterpretJoinPoll(parsed, meetingId);
                    if (outcome == true)
                    {
                        _logger.LogInformation(
                            "TeamsLiveMediaWorker attached live audio for meeting {MeetingId}.",
                            meetingId);
                        return new LiveJoinWaitResult(true, parsed.LastCallId, parsed.LastCallState, parsed.LastTerminateReason);
                    }

                    if (outcome == false)
                    {
                        _logger.LogWarning(
                            "TeamsLiveMediaWorker finished Join live for meeting {MeetingId} without an established audio socket. call={CallId} state={State} reason={Reason}",
                            meetingId,
                            parsed.LastCallId ?? "(none)",
                            parsed.LastCallState ?? "(unknown)",
                            parsed.LastTerminateReason ?? "(none)");
                        return new LiveJoinWaitResult(false, parsed.LastCallId, parsed.LastCallState, parsed.LastTerminateReason);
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
            "TeamsLiveMediaWorker did not attach live audio for meeting {MeetingId} within {TimeoutSeconds}s. call={CallId} state={State} reason={Reason}",
            meetingId,
            (int)timeout.TotalSeconds,
            lastStatus?.LastCallId ?? "(none)",
            lastStatus?.LastCallState ?? "(unknown)",
            lastStatus?.LastTerminateReason ?? "(none)");
        return new LiveJoinWaitResult(
            false,
            lastStatus?.LastCallId,
            lastStatus?.LastCallState,
            lastStatus?.LastTerminateReason);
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

    internal static LiveMediaStatus? ParseMediaStatus(string? body)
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

        var lastCallId = ReadOptionalString(root, "lastCallId");
        var lastCallState = ReadOptionalString(root, "lastCallState");
        var lastTerminateReason = ReadOptionalString(root, "lastTerminateReason");
        var learnerCameraOn = root.TryGetProperty("learnerCameraOn", out var cameraEl)
            && cameraEl.ValueKind is System.Text.Json.JsonValueKind.True;
        var videoFramesReceived = root.TryGetProperty("videoFramesReceived", out var framesEl)
            && framesEl.TryGetInt32(out var frames)
            ? frames
            : 0;
        var coachPortraitStyle = ReadOptionalString(root, "coachPortraitStyle");
        var coachSpeaking = root.TryGetProperty("coachSpeaking", out var speakingEl)
            && speakingEl.ValueKind is System.Text.Json.JsonValueKind.True;
        var coachVideoSending = root.TryGetProperty("coachVideoSending", out var sendingEl)
            && sendingEl.ValueKind is System.Text.Json.JsonValueKind.True;

        return new LiveMediaStatus(
            configured,
            attached,
            established,
            joining,
            joinFinished,
            meetingId,
            lastMeetingId,
            lastCallId,
            lastCallState,
            lastTerminateReason,
            learnerCameraOn,
            videoFramesReceived,
            coachPortraitStyle,
            coachSpeaking,
            coachVideoSending);
    }

    private static string? ReadOptionalString(System.Text.Json.JsonElement root, string name)
        => root.TryGetProperty(name, out var value)
            && value.ValueKind == System.Text.Json.JsonValueKind.String
            && !string.IsNullOrWhiteSpace(value.GetString())
            ? value.GetString()
            : null;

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
        Guid? LastMeetingId,
        string? LastCallId = null,
        string? LastCallState = null,
        string? LastTerminateReason = null,
        bool LearnerCameraOn = false,
        int VideoFramesReceived = 0,
        string? CoachPortraitStyle = null,
        bool CoachSpeaking = false,
        bool CoachVideoSending = false);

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
