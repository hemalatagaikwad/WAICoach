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
    private readonly ILogger<LiveMediaWorkerNotifier> _logger;

    public LiveMediaWorkerNotifier(
        HttpClient httpClient,
        IOptions<LiveMediaWorkerOptions> options,
        ILogger<LiveMediaWorkerNotifier> logger)
    {
        _httpClient = httpClient;
        _logger = logger;

        var baseUrl = options.Value.NotifyUrl?.Trim();
        if (!string.IsNullOrWhiteSpace(baseUrl))
        {
            _httpClient.BaseAddress = new Uri(baseUrl.TrimEnd('/') + "/");
        }

        _httpClient.Timeout = TimeSpan.FromSeconds(30);
    }

    public async Task<bool> NotifyJoinAsync(Guid meetingId, CancellationToken cancellationToken = default)
    {
        if (_httpClient.BaseAddress is null)
        {
            return false;
        }

        try
        {
            using var response = await _httpClient.PostAsync(
                $"internal/join/{meetingId:D}",
                content: null,
                cancellationToken);
            var body = await response.Content.ReadAsStringAsync(cancellationToken);
            if (response.IsSuccessStatusCode)
            {
                _logger.LogInformation(
                    "Notified TeamsLiveMediaWorker to join meeting {MeetingId} ({Status})",
                    meetingId,
                    (int)response.StatusCode);
                return true;
            }

            _logger.LogWarning(
                "TeamsLiveMediaWorker returned HTTP {Status} for join {MeetingId}. Body={Body}. Start the worker on the Windows VM and proxy /internal/join to port 5290.",
                (int)response.StatusCode,
                meetingId,
                Truncate(body));
            return false;
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException)
        {
            _logger.LogWarning(
                ex,
                "Could not reach TeamsLiveMediaWorker at {BaseAddress}. Session is still saved; live audio needs the worker.",
                _httpClient.BaseAddress);
            return false;
        }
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
