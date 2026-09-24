namespace WaiCoach.Api.Services;

public class MeetingCallJoinWorker : BackgroundService
{
    private readonly IServiceScopeFactory _scopeFactory;
    private readonly ILogger<MeetingCallJoinWorker> _logger;

    public MeetingCallJoinWorker(
        IServiceScopeFactory scopeFactory,
        ILogger<MeetingCallJoinWorker> logger)
    {
        _scopeFactory = scopeFactory;
        _logger = logger;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                using var scope = _scopeFactory.CreateScope();
                var calls = scope.ServiceProvider.GetRequiredService<IMeetingVoiceCallService>();

                // Join live hang-up is not ACS CallDisconnected. Poll the worker so
                // POST /complete still runs after Graph encrypts the calling payload.
                // Calendar auto-join is intentionally not run here; the coach joins only
                // when someone clicks Join live / Call learner / Add AI in the app.
                await calls.TryCompleteLiveJoinsFromCallingAsync(json: null, stoppingToken);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Scheduled AI call worker failed.");
            }

            try
            {
                await Task.Delay(TimeSpan.FromSeconds(10), stoppingToken);
            }
            catch (OperationCanceledException)
            {
                break;
            }
        }
    }
}
