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
    private readonly AzureSpeechOptions _speech;
    private readonly ILogger<Worker> _logger;

    public Worker(
        WaiCoachApiClient api,
        TeamsCallService teamsCall,
        TeamsMediaService teamsMedia,
        LiveTurnLoop turns,
        LiveConversationHost conversation,
        LiveJoinQueue joins,
        IOptions<TeamsMediaOptions> options,
        IOptions<AzureSpeechOptions> speech,
        ILogger<Worker> logger)
    {
        _api = api;
        _teamsCall = teamsCall;
        _teamsMedia = teamsMedia;
        _turns = turns;
        _conversation = conversation;
        _joins = joins;
        _options = options.Value;
        _speech = speech.Value;
        _logger = logger;
    }

    public override async Task StopAsync(CancellationToken cancellationToken)
    {
        try
        {
            await _teamsCall.HangUpAsync();
        }
        catch (Exception ex)
        {
            _logger.LogDebug(ex, "Hang-up during worker stop failed.");
        }

        await base.StopAsync(cancellationToken);
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        _logger.LogInformation(
            "WAI Coach TeamsLiveMediaWorker started. EnableLiveTeamsMedia={Enabled} liveMediaConfigured={Configured}",
            _options.EnableLiveTeamsMedia,
            _teamsCall.IsLiveMediaConfigured);

        if (!_teamsCall.IsLiveMediaConfigured)
        {
            _teamsCall.LogIncompleteLiveMediaConfig();
        }

        if (_teamsCall.IsLiveMediaConfigured)
        {
            try
            {
                _teamsCall.EnsureInitialized();
                _logger.LogInformation(
                    "Graph communications client is ready. NotificationUrl={NotifyUrl} FQDN={Fqdn} HttpsListenPort={HttpsPort} MediaPort={MediaPort}",
                    _options.NotificationUrl,
                    _options.ServiceFqdn,
                    _options.HttpsListenPort,
                    _options.MediaPublicPort);
            }
            catch (Exception ex)
            {
                _logger.LogError(
                    ex,
                    "Live media platform failed to start. Join live cannot put the coach in Teams until this is fixed.");
            }
        }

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
            "Waiting for Join live at {ListenUrl}/internal/join/{{meetingId}}. Add AI and Call learner are unchanged.",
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
                _logger.LogError(ex, "Live join failed for meeting {MeetingId}.", meetingId);
            }
        }
    }

    private async Task RunMeetingAsync(Guid meetingId, CancellationToken stoppingToken)
    {
        using var meetingCts = CancellationTokenSource.CreateLinkedTokenSource(stoppingToken);
        void OnCallDisconnected() => meetingCts.Cancel();
        _teamsCall.CallDisconnected += OnCallDisconnected;
        try
        {
            _conversation.BindToMeeting(meetingId);
            await _conversation.AttachExistingMeetingSessionAsync(meetingId, stoppingToken);

            if (string.IsNullOrWhiteSpace(_speech.SubscriptionKey))
            {
                _logger.LogWarning(
                    "Skipping live Teams audio for meeting {MeetingId}; AzureSpeech:SubscriptionKey is empty on the worker.",
                    meetingId);
            }
            else
            {
                await _teamsCall.TryJoinAndAttachAsync(meetingId, stoppingToken);
            }

            _logger.LogInformation(
                "Join live attempt finished for meeting {MeetingId}. Live audio socket attached={Attached}.",
                meetingId,
                _teamsMedia.HasLiveSocket);

            if (_teamsMedia.HasLiveSocket)
            {
                await RunConversationAsync(complete: true, meetingCts.Token);
                return;
            }

            try
            {
                await _teamsCall.HangUpAsync();
            }
            catch (Exception ex)
            {
                _logger.LogDebug(ex, "Hang-up of failed live join for meeting {MeetingId} failed.", meetingId);
            }

            await EnsureCoachVisibleAsync(meetingId, stoppingToken);
            await _conversation.VerifyPersistedAsync(stoppingToken);
            _logger.LogInformation(
                "Session is ready for meeting {MeetingId}. Live RTP needs EnableLiveTeamsMedia=true on a Windows x64 VM. This meeting was not auto-completed.",
                meetingId);
        }
        finally
        {
            _teamsCall.CallDisconnected -= OnCallDisconnected;
            if (_teamsMedia.HasLiveSocket)
            {
                try
                {
                    await _teamsCall.HangUpAsync();
                }
                catch (Exception ex)
                {
                    _logger.LogDebug(ex, "Hang-up after meeting {MeetingId} failed.", meetingId);
                }
            }
        }
    }

    private async Task EnsureCoachVisibleAsync(Guid meetingId, CancellationToken cancellationToken)
    {
        try
        {
            var meeting = await _api.GetMeetingAsync(meetingId, cancellationToken);
            var callId = meeting?.AcsCallConnectionId;
            var alreadyInMeeting = !string.IsNullOrWhiteSpace(callId)
                && !string.Equals(callId, "live-worker", StringComparison.OrdinalIgnoreCase);
            if (alreadyInMeeting)
            {
                _logger.LogInformation(
                    "WAI Coach is already in Teams meeting {MeetingId} as Graph call {CallId}.",
                    meetingId,
                    callId);
                return;
            }

            await _api.ConnectAiAsync(meetingId, cancellationToken);
            _logger.LogInformation(
                "Live media did not attach. Add AI joined meeting {MeetingId} so the coach stays in the roster.",
                meetingId);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Could not Add AI after live join failed for meeting {MeetingId}.", meetingId);
        }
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
            _logger.LogWarning("Feedback was cancelled before it finished.");
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Complete + feedback failed.");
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
