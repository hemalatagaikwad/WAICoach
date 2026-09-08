using Microsoft.Extensions.Options;
using WaiCoach.TeamsLiveMediaWorker.Clients;
using WaiCoach.TeamsLiveMediaWorker.Configuration;

namespace WaiCoach.TeamsLiveMediaWorker.Services;

public sealed class Worker : BackgroundService
{
    private readonly WaiCoachApiClient _api;
    private readonly TeamsCallService _teamsCall;
    private readonly TeamsMediaService _teamsMedia;
    private readonly LiveTurnLoop _turns;
    private readonly LiveConversationHost _conversation;
    private readonly LiveJoinQueue _joins;
    private readonly TeamsMediaOptions _options;
    private readonly ILogger<Worker> _logger;

    public Worker(
        WaiCoachApiClient api,
        TeamsCallService teamsCall,
        TeamsMediaService teamsMedia,
        LiveTurnLoop turns,
        LiveConversationHost conversation,
        LiveJoinQueue joins,
        IOptions<TeamsMediaOptions> options,
        ILogger<Worker> logger)
    {
        _api = api;
        _teamsCall = teamsCall;
        _teamsMedia = teamsMedia;
        _turns = turns;
        _conversation = conversation;
        _joins = joins;
        _options = options.Value;
        _logger = logger;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        _logger.LogInformation("WAI Coach TeamsLiveMediaWorker started (Phase 11 Join live).");

        await _api.PingAsync(stoppingToken);

        if (_options.RunLocalTestTurns)
        {
            await _teamsCall.TryJoinAndAttachAsync(cancellationToken: stoppingToken);
            await RunConversationAsync(complete: true, stoppingToken);
            await WaitUntilStoppedAsync(stoppingToken);
            return;
        }

        if (_options.TestMeetingId != Guid.Empty)
        {
            await RunMeetingAsync(_options.TestMeetingId, stoppingToken);
            await WaitUntilStoppedAsync(stoppingToken);
            return;
        }

        _logger.LogInformation(
            "Phase 11 waiting for Join live at {ListenUrl}/internal/join/{{meetingId}}. Add AI and Call learner are unchanged.",
            string.IsNullOrWhiteSpace(_options.ListenUrl) ? "http://localhost:5290" : _options.ListenUrl.TrimEnd('/'));

        await foreach (var meetingId in _joins.ReadAllAsync(stoppingToken))
        {
            try
            {
                await RunMeetingAsync(meetingId, stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                return;
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Phase 11 failed for meeting {MeetingId}.", meetingId);
            }
        }
    }

    private async Task RunMeetingAsync(Guid meetingId, CancellationToken stoppingToken)
    {
        _conversation.BindToMeeting(meetingId);
        await _conversation.AttachExistingMeetingSessionAsync(meetingId, stoppingToken);
        await _teamsCall.TryJoinAndAttachAsync(meetingId, stoppingToken);

        if (_teamsMedia.HasLiveSocket)
        {
            await RunConversationAsync(complete: true, stoppingToken);
            return;
        }

        await _conversation.VerifyPersistedAsync(stoppingToken);
        _logger.LogInformation(
            "Phase 11 session is ready for meeting {MeetingId}. Live RTP needs EnableLiveTeamsMedia on a Windows x64 VM. This meeting was not auto-completed.",
            meetingId);
    }

    private async Task RunConversationAsync(bool complete, CancellationToken stoppingToken)
    {
        try
        {
            await _turns.RunAsync(stoppingToken);
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Live turn loop failed.");
        }

        try
        {
            using var finish = new CancellationTokenSource(TimeSpan.FromSeconds(120));
            await _conversation.VerifyPersistedAsync(finish.Token);
            if (complete)
            {
                await _conversation.CompleteWithFeedbackAsync(finish.Token);
            }
        }
        catch (OperationCanceledException)
        {
            _logger.LogWarning("Phase 10 feedback was cancelled before it finished.");
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Phase 10 complete + feedback failed.");
        }
    }

    private static async Task WaitUntilStoppedAsync(CancellationToken stoppingToken)
    {
        try
        {
            await Task.Delay(Timeout.Infinite, stoppingToken);
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
        }
    }
}
