using Microsoft.Extensions.Options;
using WaiCoach.Api.Options;

namespace WaiCoach.Api.Services;

public interface ILiveMediaWorkerNotifier
{
    Task<bool> NotifyJoinAsync(Guid meetingId, CancellationToken cancellationToken = default);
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
        _httpClient.Timeout = TimeSpan.FromSeconds(12);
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
