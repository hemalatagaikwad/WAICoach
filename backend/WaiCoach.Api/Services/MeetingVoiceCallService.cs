using System.Collections.Concurrent;
using System.Text.Json;
using System.Text.RegularExpressions;
using Azure.Communication.CallAutomation;
using Azure.Messaging;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using WaiCoach.Api.Data;
using WaiCoach.Api.DTOs;
using WaiCoach.Api.Entities;
using WaiCoach.Api.Options;
using WaiCoach.TeamsLiveMediaWorker.Services;

namespace WaiCoach.Api.Services;

public class MeetingVoiceCallService : IMeetingVoiceCallService
{
    public const string LiveWorkerJoinMarker = "live-worker";

    public static bool IsLiveWorkerJoinMarker(string? callId) =>
        string.Equals(callId, LiveWorkerJoinMarker, StringComparison.OrdinalIgnoreCase);

    private static readonly string[] EndPhrases =
    [
        "goodbye", "good bye", "good by",
        "let's freeze this", "lets freeze this"
    ];

    private readonly IServiceScopeFactory _scopeFactory;
    private readonly AzureCommunicationOptions _acs;
    private readonly MicrosoftGraphOptions _graphOptions;
    private readonly AzureSpeechOptions _speechOptions;
    private readonly CallAudioCache _audioCache;
    private readonly ISpeechService _speechService;
    private readonly IScenarioVoiceResolver _voiceResolver;
    private readonly ILiveMediaWorkerNotifier _liveWorker;
    private readonly IMeetingJoinGate _joinGate;
    private readonly ILogger<MeetingVoiceCallService> _logger;
    private readonly ConcurrentDictionary<Guid, CallRuntime> _runtimes = new();

    /// <summary>
    /// Graph call ids placed as 1:1 learner calls, where service-hosted media can capture
    /// audio. True while the call is live, false once Graph reports it terminated. Keyed by
    /// call id rather than meeting id so a restarted per-meeting runtime cannot lose the flag.
    /// </summary>
    private readonly ConcurrentDictionary<string, bool> _twoWayCalls = new();

    private readonly CallAutomationClient? _client;

    public MeetingVoiceCallService(
        IServiceScopeFactory scopeFactory,
        IOptions<AzureCommunicationOptions> acs,
        IOptions<MicrosoftGraphOptions> graphOptions,
        IOptions<AzureSpeechOptions> speechOptions,
        CallAudioCache audioCache,
        ISpeechService speechService,
        IScenarioVoiceResolver voiceResolver,
        ILiveMediaWorkerNotifier liveWorker,
        IMeetingJoinGate joinGate,
        ILogger<MeetingVoiceCallService> logger)
    {
        _scopeFactory = scopeFactory;
        _acs = acs.Value;
        _graphOptions = graphOptions.Value;
        _speechOptions = speechOptions.Value;
        _audioCache = audioCache;
        _speechService = speechService;
        _voiceResolver = voiceResolver;
        _liveWorker = liveWorker;
        _joinGate = joinGate;
        _logger = logger;
        if (_acs.Enabled)
        {
            _client = new CallAutomationClient(_acs.ConnectionString);
        }
    }

    public bool IsEnabled => _graphOptions.Enabled && !string.IsNullOrWhiteSpace(_graphOptions.ClientId);

    public bool IsTwoWayPeerCall(string? callId)
        => !string.IsNullOrWhiteSpace(callId)
            && !IsLiveWorkerJoinMarker(callId)
            && _twoWayCalls.ContainsKey(callId);

    public async Task<MeetingSchedule> ConnectAsync(
        Guid meetingId,
        bool force = false,
        CancellationToken cancellationToken = default)
    {
        var callbackBase = RequireCallbackBaseUrl();

        using var scope = _scopeFactory.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<WaiCoachDbContext>();
        var graph = scope.ServiceProvider.GetRequiredService<IGraphCalendarService>();
        var sessions = scope.ServiceProvider.GetRequiredService<IPracticeSessionService>();

        var meeting = await db.MeetingSchedules
            .Include(m => m.User)
            .Include(m => m.Scenario)
            .SingleOrDefaultAsync(m => m.Id == meetingId, cancellationToken)
            ?? throw new KeyNotFoundException();

        if (string.Equals(meeting.Status, "Completed", StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidOperationException("This meeting is already completed.");
        }

        if (IsLiveWorkerJoinMarker(meeting.AcsCallConnectionId))
        {
            meeting.AcsCallConnectionId = null;
        }

        if (!string.IsNullOrWhiteSpace(meeting.AcsCallConnectionId) && !force)
        {
            return meeting;
        }

        await DropPreviousCallAsync(db, meeting, cancellationToken);
        var joinRuntime = _runtimes.GetOrAdd(meetingId, _ => new CallRuntime());
        Interlocked.Exchange(ref joinRuntime.OpeningPlayed, 0);
        Interlocked.Exchange(ref joinRuntime.ListenSkipLogged, 0);

        if (!TeamsMeetingUrls.IsNativeTeamsJoinUrl(meeting.JoinUrl))
        {
            throw new InvalidOperationException(
                "This meeting has no Microsoft Teams join link. Schedule a new meeting after Graph calendar is enabled.");
        }

        var organizerEmail = FirstEmail(meeting.CalendarOwnerEmail(), meeting.AttendeeEmail);
        if (string.IsNullOrWhiteSpace(organizerEmail))
        {
            throw new InvalidOperationException("The meeting needs an organizer mailbox.");
        }

        var joinInfo = await graph.GetOnlineMeetingJoinInfoAsync(
            organizerEmail,
            meeting.OnlineMeetingId,
            meeting.JoinUrl,
            cancellationToken);

        if (!string.IsNullOrWhiteSpace(joinInfo.OnlineMeetingId))
        {
            meeting.OnlineMeetingId = joinInfo.OnlineMeetingId;
            await graph.TryAllowEveryoneToBypassLobbyAsync(
                organizerEmail,
                joinInfo.OnlineMeetingId,
                cancellationToken);
        }

        await EnsureSessionAsync(meeting, sessions, cancellationToken);
        await db.SaveChangesAsync(cancellationToken);

        var callback = $"{TrimBase(callbackBase)}/api/graph-calls/callback?meetingId={meeting.Id}";
        var callId = await graph.JoinTeamsMeetingAsync(joinInfo, callback, cancellationToken);

        meeting.AcsCallConnectionId = callId;
        meeting.Status = "InProgress";
        meeting.UpdatedAt = DateTime.UtcNow;
        await db.SaveChangesAsync(cancellationToken);

        _logger.LogInformation(
            "WAI Coach joined Teams meeting {MeetingId} as Graph call {CallId}",
            meeting.Id,
            callId);

        var joinedMeetingId = meeting.Id;
        var joinedCallId = callId;
        _ = Task.Run(async () =>
        {
            try
            {
                await Task.Delay(TimeSpan.FromSeconds(3), CancellationToken.None);
                await PlayGraphOpeningAsync(joinedMeetingId, joinedCallId, CancellationToken.None);
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Delayed opening prompt failed for meeting {MeetingId}.", joinedMeetingId);
            }
        }, CancellationToken.None);

        return meeting;
    }

    public async Task PrepareLiveWorkerJoinAsync(
        Guid meetingId,
        bool dropExistingJoin = true,
        CancellationToken cancellationToken = default)
    {
        using var scope = _scopeFactory.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<WaiCoachDbContext>();
        var graph = scope.ServiceProvider.GetRequiredService<IGraphCalendarService>();

        var meeting = await db.MeetingSchedules
            .Include(m => m.User)
            .SingleOrDefaultAsync(m => m.Id == meetingId, cancellationToken)
            ?? throw new KeyNotFoundException();

        if (string.Equals(meeting.Status, "Completed", StringComparison.OrdinalIgnoreCase))
        {
            return;
        }

        var organizerEmail = FirstEmail(meeting.CalendarOwnerEmail(), meeting.AttendeeEmail);
        if (!string.IsNullOrWhiteSpace(organizerEmail)
            && TeamsMeetingUrls.IsNativeTeamsJoinUrl(meeting.JoinUrl))
        {
            var joinInfo = await graph.GetOnlineMeetingJoinInfoAsync(
                organizerEmail,
                meeting.OnlineMeetingId,
                meeting.JoinUrl,
                cancellationToken);
            if (!string.IsNullOrWhiteSpace(joinInfo.OnlineMeetingId))
            {
                meeting.OnlineMeetingId = joinInfo.OnlineMeetingId;
                await graph.TryAllowEveryoneToBypassLobbyAsync(
                    organizerEmail,
                    joinInfo.OnlineMeetingId,
                    cancellationToken);
            }
        }

        if (dropExistingJoin
            && !string.Equals(meeting.AcsCallConnectionId, LiveWorkerJoinMarker, StringComparison.OrdinalIgnoreCase)
            && !string.IsNullOrWhiteSpace(meeting.AcsCallConnectionId))
        {
            await DropPreviousCallAsync(db, meeting, cancellationToken);
        }

        if (dropExistingJoin)
        {
            meeting.AcsCallConnectionId = LiveWorkerJoinMarker;
        }

        meeting.UpdatedAt = DateTime.UtcNow;
        await db.SaveChangesAsync(cancellationToken);
        _logger.LogInformation(
            "Prepared meeting {MeetingId} for live join (lobby bypass; dropExisting={Drop}).",
            meetingId,
            dropExistingJoin);
    }

    public async Task<MeetingSchedule> CallLearnerAsync(
        Guid meetingId,
        CancellationToken cancellationToken = default,
        bool dropExistingJoin = true)
    {
        var callbackBase = RequireCallbackBaseUrl();

        using var scope = _scopeFactory.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<WaiCoachDbContext>();
        var graph = scope.ServiceProvider.GetRequiredService<IGraphCalendarService>();
        var sessions = scope.ServiceProvider.GetRequiredService<IPracticeSessionService>();

        var meeting = await db.MeetingSchedules
            .Include(m => m.User)
            .Include(m => m.Scenario)
            .SingleOrDefaultAsync(m => m.Id == meetingId, cancellationToken)
            ?? throw new KeyNotFoundException();

        if (string.Equals(meeting.Status, "Completed", StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidOperationException("This meeting is already completed.");
        }

        var learnerEmail = FirstEmail(meeting.User?.Email, meeting.AttendeeEmail);
        if (string.IsNullOrWhiteSpace(learnerEmail))
        {
            throw new InvalidOperationException(
                "The learner needs a Microsoft 365 email so Teams knows who to ring.");
        }

        var learnerObjectId = await graph.GetUserObjectIdByEmailAsync(learnerEmail, cancellationToken);

        await EnsureSessionAsync(meeting, sessions, cancellationToken);
        await db.SaveChangesAsync(cancellationToken);
        if (dropExistingJoin)
        {
            await DropPreviousCallAsync(db, meeting, cancellationToken);
        }

        // Set before placing the call so the very first playPrompt callback already
        // knows this call may listen.
        var runtime = _runtimes.GetOrAdd(meeting.Id, _ => new CallRuntime());
        Interlocked.Exchange(ref runtime.TwoWayAudio, 1);
        runtime.CheckIn ??= CreateMeetingCheckIn(meeting);

        var callback = $"{TrimBase(callbackBase)}/api/graph-calls/callback?meetingId={meeting.Id}";

        string callId;
        try
        {
            callId = await graph.StartOneOnOneCallAsync(learnerObjectId, callback, cancellationToken);
        }
        catch
        {
            _runtimes.TryRemove(meeting.Id, out _);
            throw;
        }

        _twoWayCalls[callId] = true;
        meeting.AcsCallConnectionId = callId;
        meeting.Status = "InProgress";
        meeting.UpdatedAt = DateTime.UtcNow;
        await db.SaveChangesAsync(cancellationToken);

        _logger.LogInformation(
            "WAI Coach is ringing {Email} for meeting {MeetingId} as Graph call {CallId} (two-way voice)",
            learnerEmail,
            meeting.Id,
            callId);

        return meeting;
    }

    public async Task HandleCallbackEventsAsync(
        IEnumerable<CloudEvent> events,
        CancellationToken cancellationToken = default)
    {
        if (_client is null)
        {
            return;
        }

        foreach (var cloudEvent in events)
        {
            CallAutomationEventBase parsed;
            try
            {
                parsed = CallAutomationEventParser.Parse(cloudEvent);
            }
            catch (Exception ex)
            {
                _logger.LogDebug(ex, "Ignoring non-ACS cloud event {Type}", cloudEvent.Type);
                continue;
            }

            var meetingId = TryParseMeetingId(parsed.OperationContext, parsed.CorrelationId);
            if (meetingId is null)
            {
                continue;
            }

            switch (parsed)
            {
                case CallConnected:
                    await OnCallConnectedAsync(meetingId.Value, parsed.CallConnectionId, cancellationToken);
                    break;
                case PlayCompleted:
                    MarkPlaying(meetingId.Value, false);
                    break;
                case PlayFailed failed:
                    _logger.LogWarning("Play failed for meeting {MeetingId}: {Result}", meetingId, failed.ResultInformation?.Message);
                    MarkPlaying(meetingId.Value, false);
                    break;
                case CallDisconnected:
                    await OnCallDisconnectedAsync(meetingId.Value, parsed.CallConnectionId, cancellationToken);
                    break;
            }
        }
    }

    public async Task HandleGraphNotificationsAsync(
        string json,
        Guid? meetingId,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(json))
        {
            return;
        }

        JsonDocument doc;
        try
        {
            doc = JsonDocument.Parse(json);
        }
        catch (JsonException ex)
        {
            _logger.LogWarning(ex, "Graph calling callback was not JSON.");
            return;
        }

        using (doc)
        {
            if (!doc.RootElement.TryGetProperty("value", out var values)
                || values.ValueKind != JsonValueKind.Array)
            {
                return;
            }

            foreach (var notification in values.EnumerateArray())
            {
                await HandleGraphNotificationAsync(notification, meetingId, cancellationToken);
            }
        }
    }

    public async Task TryCompleteLiveJoinsFromCallingAsync(
        string? json,
        CancellationToken cancellationToken = default)
    {
        var snapshot = await _liveWorker.GetSnapshotAsync(cancellationToken);
        if (!GraphCallEndedParser.ShouldCompleteLiveJoin(
                json,
                snapshot?.Attached == true,
                snapshot?.Joining == true,
                snapshot?.LastCallState))
        {
            return;
        }

        _logger.LogDebug(
            "Live call end detected. graphEnded={GraphEnded} attached={Attached} joining={Joining} established={Established} state={State} meeting={MeetingId}",
            GraphCallEndedParser.IsCallEnded(json),
            snapshot?.Attached,
            snapshot?.Joining,
            snapshot?.Established,
            snapshot?.LastCallState,
            snapshot?.LastMeetingId ?? snapshot?.MeetingId);

        var meetingId = snapshot?.LastMeetingId
            ?? snapshot?.MeetingId
            ?? Guid.Empty;
        if (meetingId != Guid.Empty)
        {
            await CompleteLiveJoinIfReadyAsync(meetingId, cancellationToken);
            return;
        }

        using var scope = _scopeFactory.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<WaiCoachDbContext>();
        var liveIds = await db.MeetingSchedules
            .AsNoTracking()
            .Where(m => m.Status != "Completed"
                && m.AcsCallConnectionId == LiveWorkerJoinMarker)
            .Select(m => m.Id)
            .ToListAsync(cancellationToken);

        foreach (var id in liveIds)
        {
            await CompleteLiveJoinIfReadyAsync(id, cancellationToken);
        }
    }

    private async Task CompleteLiveJoinIfReadyAsync(Guid meetingId, CancellationToken cancellationToken)
    {
        using var scope = _scopeFactory.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<WaiCoachDbContext>();
        var meeting = await db.MeetingSchedules
            .AsNoTracking()
            .SingleOrDefaultAsync(m => m.Id == meetingId, cancellationToken);

        if (meeting is null
            || string.Equals(meeting.Status, "Completed", StringComparison.OrdinalIgnoreCase)
            || !IsLiveWorkerJoinMarker(meeting.AcsCallConnectionId)
            || meeting.SessionId is null)
        {
            return;
        }

        var hasLearnerUtterance = await db.ConversationMessages.AnyAsync(
            m => m.SessionId == meeting.SessionId
                && m.SenderType == "User",
            cancellationToken);
        if (!hasLearnerUtterance)
        {
            _logger.LogDebug(
                "Live Graph call ended for meeting {MeetingId} but there are no learner messages yet; leaving the meeting InProgress so Join live can be retried.",
                meetingId);
            return;
        }

        _logger.LogInformation(
            "Live Graph call ended for meeting {MeetingId}; generating feedback the same way as Call learner.",
            meetingId);
        await OnCallDisconnectedAsync(meetingId, LiveWorkerJoinMarker, cancellationToken);
    }

    public async Task SpeakForSessionAsync(
        Guid sessionId,
        string text,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return;
        }

        using var scope = _scopeFactory.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<WaiCoachDbContext>();

        var meeting = await db.MeetingSchedules
            .AsNoTracking()
            .Where(m => m.SessionId == sessionId
                && m.AcsCallConnectionId != null
                && m.Status != "Completed")
            .Select(m => new { m.Id, CallId = m.AcsCallConnectionId! })
            .FirstOrDefaultAsync(cancellationToken);

        if (meeting is null)
        {
            return;
        }

        await PlayGraphPromptAsync(meeting.Id, meeting.CallId, text, cancellationToken);
    }

    public async Task HandleMediaAudioAsync(
        Guid meetingId,
        byte[] pcm,
        CancellationToken cancellationToken = default)
    {
        var runtime = _runtimes.GetOrAdd(meetingId, _ => new CallRuntime());
        if (runtime.Speech is null)
        {
            if (string.IsNullOrWhiteSpace(_speechOptions.SubscriptionKey))
            {
                return;
            }

            var speech = new StreamingSpeechSession(_speechOptions, _logger);
            if (Interlocked.CompareExchange(ref runtime.Speech, speech, null) is null)
            {
                speech.SpeechRecognized += text =>
                {
                    _ = Task.Run(() => HandleRecognizedAsync(meetingId, text), CancellationToken.None);
                };
                await speech.StartAsync();
            }
            else
            {
                await speech.DisposeAsync();
            }
        }

        runtime.Speech?.WritePcm(pcm);
        await Task.CompletedTask;
    }

    public async Task TryConnectDueMeetingsAsync(CancellationToken cancellationToken = default)
    {
        if (!IsEnabled || !_acs.AutoJoinCalendarMeetings)
        {
            return;
        }

        await PrewarmUpcomingOpeningsAsync(DateTime.UtcNow, cancellationToken);

        var callbackBase = ResolveCallbackBaseUrl();
        if (string.IsNullOrWhiteSpace(callbackBase))
        {
            return;
        }

        using var scope = _scopeFactory.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<WaiCoachDbContext>();
        var now = DateTime.UtcNow;
        var from = now.AddMinutes(-_acs.JoinWindowMinutes);
        var to = now.AddMinutes(_acs.JoinLeadMinutes);

        var due = await db.MeetingSchedules
            .AsNoTracking()
            .Where(m => m.Status != "Completed"
                && m.AcsCallConnectionId == null
                && m.JoinUrl != null
                && (m.JoinUrl.Contains("teams.microsoft.com") || m.JoinUrl.Contains("teams.live.com"))
                && m.ScheduledAt >= from
                && m.ScheduledAt <= to)
            .Select(m => m.Id)
            .ToListAsync(cancellationToken);

        foreach (var id in due)
        {
            if (_runtimes.TryGetValue(id, out var runtime) && runtime.TwoWayAudio == 1)
            {
                _logger.LogInformation(
                    "Skipping calendar auto-join for meeting {MeetingId}; a one-to-one coach call is already in progress.",
                    id);
                continue;
            }

            try
            {
                await JoinScheduledTeamsMeetingAsync(id, cancellationToken);
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Automatic Teams meeting join failed for meeting {MeetingId}", id);
            }
        }
    }

    private const int OpeningPrewarmLeadMinutes = 5;

    /// <summary>
    /// Creates the coach session and its opening line shortly before a Teams meeting starts, so the
    /// LLM call is not on the join path. Leaves the meeting status alone; the join flow still marks it In Progress.
    /// </summary>
    private async Task PrewarmUpcomingOpeningsAsync(DateTime now, CancellationToken cancellationToken)
    {
        using var scope = _scopeFactory.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<WaiCoachDbContext>();
        var sessions = scope.ServiceProvider.GetRequiredService<IPracticeSessionService>();

        var upcoming = await db.MeetingSchedules
            .Include(m => m.Scenario)
            .Where(m => m.Status == "Scheduled"
                && m.SessionId == null
                && m.AcsCallConnectionId == null
                && m.JoinUrl != null
                && (m.JoinUrl.Contains("teams.microsoft.com") || m.JoinUrl.Contains("teams.live.com"))
                && m.ScheduledAt > now
                && m.ScheduledAt <= now.AddMinutes(OpeningPrewarmLeadMinutes))
            .ToListAsync(cancellationToken);

        foreach (var meeting in upcoming)
        {
            if (meeting.Scenario is null)
            {
                continue;
            }

            try
            {
                var session = await sessions.CreateWithOpeningAsync(
                    meeting.UserId,
                    meeting.Scenario,
                    cancellationToken,
                    spokenTurn: true,
                    agenda: meeting.Agenda);
                meeting.SessionId = session.Id;
                meeting.PracticeSession = session;
                meeting.UpdatedAt = DateTime.UtcNow;
                await db.SaveChangesAsync(cancellationToken);

                _logger.LogInformation(
                    "Prepared coach session {SessionId} and opening line for meeting {MeetingId} before the join.",
                    session.Id,
                    meeting.Id);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                _logger.LogWarning(ex, "Could not prepare the opening line for meeting {MeetingId}; the join will retry it.", meeting.Id);
            }
        }
    }

    /// <summary>
    /// Puts WAI Coach in the calendar Teams meeting (live worker when configured, otherwise Add AI)
    /// so the learner sees the coach after joining from Teams calendar.
    /// </summary>
    private async Task JoinScheduledTeamsMeetingAsync(Guid meetingId, CancellationToken cancellationToken)
    {
        using var joinLease = _joinGate.TryEnter(meetingId);
        if (joinLease is null)
        {
            _logger.LogInformation(
                "Skipping calendar auto-join for meeting {MeetingId}; a join is already in progress.",
                meetingId);
            return;
        }

        using (var scope = _scopeFactory.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<WaiCoachDbContext>();
            var sessions = scope.ServiceProvider.GetRequiredService<IPracticeSessionService>();
            var meeting = await db.MeetingSchedules
                .Include(m => m.Scenario)
                .Include(m => m.User)
                .SingleOrDefaultAsync(m => m.Id == meetingId, cancellationToken);
            if (meeting is null
                || string.Equals(meeting.Status, "Completed", StringComparison.OrdinalIgnoreCase)
                || !string.IsNullOrWhiteSpace(meeting.AcsCallConnectionId))
            {
                return;
            }

            await EnsureSessionAsync(meeting, sessions, cancellationToken);
            meeting.Status = "InProgress";
            meeting.UpdatedAt = DateTime.UtcNow;
            await db.SaveChangesAsync(cancellationToken);
        }

        var liveReady = await _liveWorker.IsLiveMediaConfiguredAsync(cancellationToken) == true;
        try
        {
            await PrepareLiveWorkerJoinAsync(meetingId, dropExistingJoin: liveReady, cancellationToken);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Lobby bypass failed for calendar join {MeetingId}.", meetingId);
        }

        var liveAttached = false;
        if (liveReady)
        {
            await Task.Delay(TimeSpan.FromSeconds(5), cancellationToken);
            var notified = await _liveWorker.NotifyJoinAsync(meetingId, cancellationToken);
            if (notified)
            {
                var joinWait = await _liveWorker.WaitUntilMediaAttachedAsync(
                    meetingId,
                    TimeSpan.FromSeconds(50),
                    cancellationToken);
                liveAttached = joinWait.Attached;
            }
        }
        else
        {
            await _liveWorker.NotifyJoinAsync(meetingId, cancellationToken);
        }

        if (liveAttached)
        {
            _logger.LogInformation(
                "Calendar auto-join attached live meeting audio for {MeetingId}. The coach is in the Teams meeting.",
                meetingId);
            return;
        }

        _logger.LogWarning(
            "Live worker did not attach for calendar meeting {MeetingId}; starting a one-to-one coach call for real-time two-way voice instead of speak-only Graph Join.",
            meetingId);
        await StartOneToOneFallbackAsync(meetingId, workerMayBeInMeeting: liveReady, cancellationToken);
    }

    /// <summary>
    /// Falls back to a one-to-one learner call. When the VM worker was asked to join, it may already be in
    /// the Teams meeting without audio, so first ask it to leave. Otherwise the meeting shows two coaches.
    /// </summary>
    private async Task StartOneToOneFallbackAsync(
        Guid meetingId,
        bool workerMayBeInMeeting,
        CancellationToken cancellationToken = default)
    {
        if (workerMayBeInMeeting)
        {
            var left = await _liveWorker.RequestHangUpAsync(meetingId, cancellationToken);
            _logger.LogInformation(
                "Asked live worker to leave meeting {MeetingId} before the one-to-one fallback (left={Left}).",
                meetingId,
                left);
        }

        await CallLearnerAsync(meetingId, cancellationToken);
    }

    private async Task OnCallConnectedAsync(
        Guid meetingId,
        string? connectionId,
        CancellationToken cancellationToken)
    {
        using var scope = _scopeFactory.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<WaiCoachDbContext>();
        var sessions = scope.ServiceProvider.GetRequiredService<IPracticeSessionService>();

        var meeting = await db.MeetingSchedules
            .Include(m => m.Scenario)
            .Include(m => m.PracticeSession)
                .ThenInclude(s => s!.Messages)
            .SingleOrDefaultAsync(m => m.Id == meetingId, cancellationToken);

        if (meeting is null)
        {
            return;
        }

        if (!string.IsNullOrWhiteSpace(connectionId))
        {
            meeting.AcsCallConnectionId = connectionId;
        }

        await EnsureSessionAsync(meeting, sessions, cancellationToken);
        await db.SaveChangesAsync(cancellationToken);
    }

    private async Task OnCallDisconnectedAsync(
        Guid meetingId,
        string? callId,
        CancellationToken cancellationToken)
    {
        using var scope = _scopeFactory.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<WaiCoachDbContext>();
        var sessions = scope.ServiceProvider.GetRequiredService<IPracticeSessionService>();
        var feedbackNotifier = scope.ServiceProvider.GetRequiredService<IPostMeetingFeedbackNotifier>();

        var meeting = await db.MeetingSchedules
            .Include(m => m.User)
            .Include(m => m.Scenario)
            .Include(m => m.PracticeSession)
                .ThenInclude(s => s!.Messages)
            .Include(m => m.PracticeSession)
                .ThenInclude(s => s!.Feedback)
            .Include(m => m.PracticeSession)
                .ThenInclude(s => s!.Scenario)
            .SingleOrDefaultAsync(m => m.Id == meetingId, cancellationToken);

        if (meeting is null || string.Equals(meeting.Status, "Completed", StringComparison.OrdinalIgnoreCase))
        {
            return;
        }

        if (!string.IsNullOrWhiteSpace(callId)
            && !IsLiveWorkerJoinMarker(meeting.AcsCallConnectionId)
            && !string.Equals(meeting.AcsCallConnectionId, callId, StringComparison.Ordinal))
        {
            _logger.LogInformation(
                "Ignoring terminate for replaced call {CallId} on meeting {MeetingId}",
                callId,
                meetingId);
            return;
        }

        if (_runtimes.TryRemove(meetingId, out var runtime) && runtime.Speech is not null)
        {
            await runtime.Speech.DisposeAsync();
        }

        var isLiveJoin = IsLiveWorkerJoinMarker(callId)
            || IsLiveWorkerJoinMarker(meeting.AcsCallConnectionId);
        meeting.AcsCallConnectionId = null;
        meeting.UpdatedAt = DateTime.UtcNow;

        var session = meeting.PracticeSession;
        WaiCoach.Api.DTOs.FeedbackDto? generatedFeedback = null;
        if (session is not null && session.Feedback is null && PracticeSessionService.HasLearnerUtterance(session.Messages))
        {
            try
            {
                generatedFeedback = await sessions.CompleteWithFeedbackAsync(session, cancellationToken);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Feedback failed after voice call for meeting {MeetingId}", meetingId);
                session.Status = "Completed";
                session.EndedAt = DateTime.UtcNow;
            }
        }
        else if (session is not null && session.Feedback is null)
        {
            session.Status = "Completed";
            session.EndedAt = DateTime.UtcNow;
        }

        meeting.Status = "Completed";
        await db.SaveChangesAsync(cancellationToken);

        var feedbackToNotify = generatedFeedback ?? session?.Feedback?.ToDto();
        if (feedbackToNotify is not null)
        {
            try
            {
                _logger.LogInformation(
                    "Sending post-meeting notifications for meeting {MeetingId} session {SessionId}.",
                    meetingId,
                    feedbackToNotify.SessionId);
                await feedbackNotifier.NotifyAsync(
                    PostMeetingFeedbackContext.ForMeeting(meeting, feedbackToNotify, isLiveJoin),
                    cancellationToken);
            }
            catch (Exception ex)
            {
                _logger.LogWarning(
                    ex,
                    "Feedback was saved but post-meeting notifications failed for meeting {MeetingId}",
                    meetingId);
            }
        }
        else
        {
            _logger.LogWarning(
                "Meeting {MeetingId} ended without feedback; skipping email and Teams chat notifications.",
                meetingId);
        }
    }

    private async Task HandleRecognizedAsync(Guid meetingId, string text)
    {
        var runtime = _runtimes.GetOrAdd(meetingId, _ => new CallRuntime());
        if (runtime.Speech?.IsPlaying == true)
        {
            return;
        }

        if (Interlocked.Exchange(ref runtime.Busy, 1) == 1)
        {
            return;
        }

        try
        {
            using var scope = _scopeFactory.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<WaiCoachDbContext>();
            var sessions = scope.ServiceProvider.GetRequiredService<IPracticeSessionService>();

            var meeting = await db.MeetingSchedules
                .Include(m => m.Scenario!)
                    .ThenInclude(s => s.Persona)
                .Include(m => m.PracticeSession)
                    .ThenInclude(s => s!.Messages)
                .SingleOrDefaultAsync(m => m.Id == meetingId);

            if (meeting?.PracticeSession is null || string.IsNullOrWhiteSpace(meeting.AcsCallConnectionId))
            {
                return;
            }

            if (IsEndPhrase(text))
            {
                await HangUpMeetingCallAsync(meeting.AcsCallConnectionId, cancellationToken: CancellationToken.None);
                return;
            }

            var (_, ai) = await sessions.ReplyToUserAsync(
                meeting.PracticeSession,
                text,
                spokenTurn: true,
                agenda: meeting.Agenda);
            var voice = meeting.Scenario is null
                ? _speechOptions.VoiceName
                : _voiceResolver.Resolve(meeting.Scenario, meeting.Scenario.Persona);
            var playTask = PlayAsync(meeting.Id, meeting.AcsCallConnectionId, ai.Message, CancellationToken.None, voice);
            await db.SaveChangesAsync();
            await playTask;
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to handle spoken turn for meeting {MeetingId}", meetingId);
        }
        finally
        {
            Interlocked.Exchange(ref runtime.Busy, 0);
        }
    }

    private async Task PlayAsync(
        Guid meetingId,
        string connectionId,
        string text,
        CancellationToken cancellationToken,
        string? voiceName = null)
    {
        if (_client is null || string.IsNullOrWhiteSpace(text))
        {
            return;
        }

        var effectiveVoice = voiceName ?? await ResolveMeetingVoiceAsync(meetingId, cancellationToken);
        MarkPlaying(meetingId, true);
        var media = _client.GetCallConnection(connectionId).GetCallMedia();

        try
        {
            if (!string.IsNullOrWhiteSpace(_acs.CognitiveServicesEndpoint))
            {
                var source = new TextSource(text)
                {
                    VoiceName = effectiveVoice
                };
                await media.PlayToAllAsync(source, cancellationToken);
                return;
            }

            var audio = await _speechService.TextToSpeechAsync(text, cancellationToken, effectiveVoice);
            var id = _audioCache.Store(audio, "audio/mpeg");
            var fileUri = new Uri($"{TrimBase(_acs.CallbackBaseUrl)}/api/calls/audio/{id}");
            await media.PlayToAllAsync(new FileSource(fileUri), cancellationToken);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to play AI audio for meeting {MeetingId}", meetingId);
            MarkPlaying(meetingId, false);
        }
    }

    private void MarkPlaying(Guid meetingId, bool playing)
    {
        var runtime = _runtimes.GetOrAdd(meetingId, _ => new CallRuntime());
        if (runtime.Speech is not null)
        {
            runtime.Speech.IsPlaying = playing;
        }
    }

    private async Task HandleGraphNotificationAsync(
        JsonElement notification,
        Guid? meetingId,
        CancellationToken cancellationToken)
    {
        var resourceUrl = ReadString(notification, "resourceUrl") ?? ReadString(notification, "resource");
        var callId = ExtractCallId(resourceUrl);
        if (!notification.TryGetProperty("resourceData", out var data)
            || data.ValueKind != JsonValueKind.Object)
        {
            return;
        }

        var odataType = ReadString(data, "@odata.type") ?? string.Empty;
        var state = ReadString(data, "state");
        var status = ReadString(data, "status");
        _logger.LogInformation(
            "Graph call notification meeting={MeetingId} call={CallId} type={ODataType} state={State} status={Status}",
            meetingId,
            callId,
            odataType,
            state,
            status);
        var clientContext = ReadString(data, "clientContext");
        var resolvedMeetingId = meetingId
            ?? TryParseMeetingId(clientContext, null)
            ?? await FindMeetingIdByCallAsync(callId, cancellationToken);

        if (odataType.Contains("call", StringComparison.OrdinalIgnoreCase)
            && !odataType.Contains("Operation", StringComparison.OrdinalIgnoreCase))
        {
            if (string.Equals(state, "established", StringComparison.OrdinalIgnoreCase)
                && resolvedMeetingId is not null
                && !string.IsNullOrWhiteSpace(callId))
            {
                await OnCallConnectedAsync(resolvedMeetingId.Value, callId, cancellationToken);
                await PlayGraphOpeningAsync(resolvedMeetingId.Value, callId, cancellationToken);
            }
            else if (string.Equals(state, "terminated", StringComparison.OrdinalIgnoreCase)
                && resolvedMeetingId is not null)
            {
                if (!string.IsNullOrWhiteSpace(callId) && _twoWayCalls.ContainsKey(callId))
                {
                    _twoWayCalls[callId] = false;
                }

                await OnCallDisconnectedAsync(resolvedMeetingId.Value, callId, cancellationToken);
            }

            return;
        }

        if (resolvedMeetingId is null || string.IsNullOrWhiteSpace(callId))
        {
            return;
        }

        if (odataType.Contains("playPromptOperation", StringComparison.OrdinalIgnoreCase)
            && string.Equals(status, "completed", StringComparison.OrdinalIgnoreCase))
        {
            MarkPlaying(resolvedMeetingId.Value, false);
            var playingRuntime = _runtimes.GetOrAdd(resolvedMeetingId.Value, _ => new CallRuntime());
            if (Volatile.Read(ref playingRuntime.CombinedPlayListen) == 1)
            {
                return;
            }

            await StartGraphListenAsync(resolvedMeetingId.Value, callId, cancellationToken);
            return;
        }

        if (odataType.Contains("recordOperation", StringComparison.OrdinalIgnoreCase))
        {
            _logger.LogInformation(
                "Graph record operation status={Status} for meeting {MeetingId} call {CallId}.",
                status,
                resolvedMeetingId,
                callId);

            if (string.Equals(status, "completed", StringComparison.OrdinalIgnoreCase))
            {
                var location = ReadString(data, "recordingLocation");
                var accessToken = ReadString(data, "recordingAccessToken");
                await HandleGraphRecordingAsync(
                    resolvedMeetingId.Value,
                    callId,
                    location,
                    accessToken,
                    cancellationToken);
                return;
            }

            if (IsFinishedRecordStatus(status))
            {
                var runtime = _runtimes.GetOrAdd(resolvedMeetingId.Value, _ => new CallRuntime());
                Interlocked.Increment(ref runtime.ListenGeneration);
                Interlocked.Exchange(ref runtime.Listening, 0);
                await StartGraphListenAsync(resolvedMeetingId.Value, callId, cancellationToken);
            }
        }
    }

    private async Task PlayGraphOpeningAsync(
        Guid meetingId,
        string callId,
        CancellationToken cancellationToken)
    {
        var runtime = _runtimes.GetOrAdd(meetingId, _ => new CallRuntime());

        using var scope = _scopeFactory.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<WaiCoachDbContext>();
        var meeting = await db.MeetingSchedules
            .Include(m => m.Scenario!)
                .ThenInclude(s => s.Persona)
            .Include(m => m.PracticeSession)
                .ThenInclude(s => s!.Messages)
            .SingleOrDefaultAsync(m => m.Id == meetingId, cancellationToken);

        var opening = meeting?.PracticeSession?.Messages
            .Where(m => m.SenderType == "AI")
            .OrderBy(m => m.CreatedAt)
            .Select(m => m.Message)
            .LastOrDefault();

        if (string.IsNullOrWhiteSpace(opening))
        {
            _logger.LogWarning("No AI opening line to speak for meeting {MeetingId}.", meetingId);
            await StartGraphListenAsync(meetingId, callId, cancellationToken);
            return;
        }

        if (Interlocked.Exchange(ref runtime.OpeningPlayed, 1) == 1)
        {
            return;
        }

        using var graphScope = _scopeFactory.CreateScope();
        var graph = graphScope.ServiceProvider.GetRequiredService<IGraphCalendarService>();
        if (!_twoWayCalls.ContainsKey(callId))
        {
            var shouldPlay = await WaitForLearnerInGraphCallAsync(
                graph,
                meetingId,
                callId,
                cancellationToken);
            if (!shouldPlay)
            {
                return;
            }
        }

        await graph.TryUnmuteCallAsync(callId, meetingId.ToString(), cancellationToken);
        var voice = meeting?.Scenario is null
            ? _speechOptions.VoiceName
            : _voiceResolver.Resolve(meeting.Scenario, meeting.Scenario.Persona);
        await PlayGraphPromptAsync(meetingId, callId, opening, cancellationToken, voice);
    }

    private async Task<bool> WaitForLearnerInGraphCallAsync(
        IGraphCalendarService graph,
        Guid meetingId,
        string callId,
        CancellationToken cancellationToken)
    {
        var deadline = DateTime.UtcNow.AddSeconds(90);
        _logger.LogInformation(
            "Waiting for a learner to join Teams meeting {MeetingId} before playing the introduction.",
            meetingId);

        while (DateTime.UtcNow < deadline)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (!_runtimes.ContainsKey(meetingId))
            {
                return false;
            }

            var hasLearner = await graph.HasHumanParticipantAsync(callId, cancellationToken);
            if (hasLearner == true)
            {
                _logger.LogInformation(
                    "Learner is in Teams meeting {MeetingId}. Pausing 3s before playing the introduction.",
                    meetingId);
                await Task.Delay(TimeSpan.FromSeconds(3), cancellationToken);
                return _runtimes.ContainsKey(meetingId);
            }

            if (hasLearner is null)
            {
                _logger.LogWarning(
                    "Could not check roster for Teams meeting {MeetingId}; playing the introduction after a short pause.",
                    meetingId);
                await Task.Delay(TimeSpan.FromSeconds(3), cancellationToken);
                return _runtimes.ContainsKey(meetingId);
            }

            await Task.Delay(TimeSpan.FromSeconds(2), cancellationToken);
        }

        _logger.LogWarning(
            "No learner was confirmed in Teams meeting {MeetingId} within 90 seconds. Playing the introduction anyway.",
            meetingId);
        return _runtimes.ContainsKey(meetingId);
    }

    private async Task PlayGraphPromptAsync(
        Guid meetingId,
        string callId,
        string text,
        CancellationToken cancellationToken,
        string? voiceName = null)
    {
        var callbackBase = ResolveCallbackBaseUrl();
        if (string.IsNullOrWhiteSpace(callbackBase) || string.IsNullOrWhiteSpace(text))
        {
            return;
        }

        if (string.IsNullOrWhiteSpace(_speechOptions.SubscriptionKey))
        {
            _logger.LogInformation("Azure Speech is not configured; AI joined the meeting without voice.");
            return;
        }

        var effectiveVoice = voiceName ?? await ResolveMeetingVoiceAsync(meetingId, cancellationToken);
        try
        {
            MarkPlaying(meetingId, true);
            var ttsStarted = System.Diagnostics.Stopwatch.StartNew();
            var audio = await _speechService.TextToSpeechWavAsync(text, cancellationToken, effectiveVoice);
            var id = _audioCache.Store(audio, "audio/wav");
            var mediaUri = $"{TrimBase(callbackBase)}/api/calls/audio/{id}";
            _logger.LogInformation(
                "TTS for meeting {MeetingId} took {ElapsedMs}ms ({Bytes} bytes)",
                meetingId,
                ttsStarted.ElapsedMilliseconds,
                audio.Length);

            using var scope = _scopeFactory.CreateScope();
            var graph = scope.ServiceProvider.GetRequiredService<IGraphCalendarService>();
            if (IsTwoWayPeerCall(callId))
            {
                if (await TryPlayAndListenAsync(
                    meetingId,
                    callId,
                    mediaUri,
                    EstimateWavDurationSeconds(audio),
                    graph,
                    cancellationToken))
                {
                    return;
                }
            }

            await graph.PlayCallPromptAsync(callId, mediaUri, meetingId.ToString(), cancellationToken);
        }
        catch (Exception ex)
        {
            MarkPlaying(meetingId, false);

            if (IsCallGone(ex))
            {
                _logger.LogInformation(
                    "Call {CallId} for meeting {MeetingId} ended before the coach could speak its reply.",
                    callId,
                    meetingId);
                return;
            }

            _logger.LogError(ex, "Graph playPrompt failed for meeting {MeetingId}", meetingId);
            await StartGraphListenAsync(meetingId, callId, cancellationToken);
        }
    }

    private async Task<bool> TryPlayAndListenAsync(
        Guid meetingId,
        string callId,
        string mediaUri,
        int promptSeconds,
        IGraphCalendarService graph,
        CancellationToken cancellationToken)
    {
        var runtime = _runtimes.GetOrAdd(meetingId, _ => new CallRuntime());
        if (Interlocked.Exchange(ref runtime.Listening, 1) == 1)
        {
            return false;
        }

        var generation = Interlocked.Increment(ref runtime.ListenGeneration);
        try
        {
            await graph.StartCallRecordingAsync(callId, meetingId.ToString(), cancellationToken, mediaUri);
            Interlocked.Exchange(ref runtime.CombinedPlayListen, 1);
            ScheduleListenWatchdog(meetingId, callId, generation, promptSeconds);
            _logger.LogInformation(
                "Playing the coach reply and listening on the same Graph turn for meeting {MeetingId} (prompt ~{PromptSeconds}s).",
                meetingId,
                promptSeconds);
            return true;
        }
        catch (Exception ex)
        {
            Interlocked.Exchange(ref runtime.Listening, 0);
            if (IsCallGone(ex))
            {
                throw;
            }

            _logger.LogWarning(
                ex,
                "Combined play-and-listen failed for meeting {MeetingId}; falling back to playPrompt then a separate listen.",
                meetingId);
            return false;
        }
    }

    private async Task StartGraphListenAsync(
        Guid meetingId,
        string callId,
        CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(_speechOptions.SubscriptionKey))
        {
            return;
        }

        if (_twoWayCalls.TryGetValue(callId, out var callIsLive))
        {
            if (!callIsLive)
            {
                _logger.LogInformation(
                    "Call {CallId} for meeting {MeetingId} has ended; not listening again.",
                    callId,
                    meetingId);
                return;
            }
        }
        else if (!_graphOptions.EnableMeetingAudioCapture)
        {
            var once = _runtimes.GetOrAdd(meetingId, _ => new CallRuntime());
            if (Interlocked.Exchange(ref once.ListenSkipLogged, 1) == 0)
            {
                _logger.LogInformation(
                    "Meeting {MeetingId} is speak-only in Teams. Graph cannot hear meeting audio, so the coach will ring the learner for a two-way call after the opening.",
                    meetingId);
            }

            await TryRingLearnerAfterMeetingOpeningAsync(meetingId, cancellationToken);
            return;
        }

        // Idle point: the coach has just finished listening to silence, so it is safe to speak here.
        if (await TryRunMeetingCheckInAtIdleAsync(
                meetingId,
                callId,
                _runtimes.GetOrAdd(meetingId, _ => new CallRuntime()),
                cancellationToken))
        {
            return;
        }

        var runtime = _runtimes.GetOrAdd(meetingId, _ => new CallRuntime());
        if (Interlocked.Exchange(ref runtime.Listening, 1) == 1)
        {
            return;
        }

        var generation = Interlocked.Increment(ref runtime.ListenGeneration);
        try
        {
            using var scope = _scopeFactory.CreateScope();
            var graph = scope.ServiceProvider.GetRequiredService<IGraphCalendarService>();
            await graph.StartCallRecordingAsync(callId, meetingId.ToString(), cancellationToken);
            ScheduleListenWatchdog(meetingId, callId, generation);
        }
        catch (Exception ex)
        {
            Interlocked.Exchange(ref runtime.Listening, 0);

            if (IsCallGone(ex))
            {
                _logger.LogInformation("Call {CallId} ended before the coach could listen again.", callId);
                return;
            }

            _logger.LogWarning(
                ex,
                "Graph recordResponse failed for meeting {MeetingId}. The AI is still in the meeting roster.",
                meetingId);
        }
    }

    private async Task TryRingLearnerAfterMeetingOpeningAsync(
        Guid meetingId,
        CancellationToken cancellationToken)
    {
        var runtime = _runtimes.GetOrAdd(meetingId, _ => new CallRuntime());
        if (Interlocked.Exchange(ref runtime.TwoWayRingStarted, 1) == 1)
        {
            return;
        }

        try
        {
            await CallLearnerAsync(meetingId, cancellationToken, dropExistingJoin: false);
            _logger.LogInformation(
                "Rang the learner after the meeting opening for {MeetingId} so they can reply on a two-way call.",
                meetingId);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(
                ex,
                "Could not ring the learner after the meeting opening for {MeetingId}. Use Talk to WAI Coach.",
                meetingId);
        }
    }

    private async Task HandleGraphRecordingAsync(
        Guid meetingId,
        string callId,
        string? location,
        string? accessToken,
        CancellationToken cancellationToken)
    {
        var runtime = _runtimes.GetOrAdd(meetingId, _ => new CallRuntime());
        Interlocked.Increment(ref runtime.ListenGeneration);
        Interlocked.Exchange(ref runtime.Listening, 0);
        Interlocked.Exchange(ref runtime.CombinedPlayListen, 0);
        MarkPlaying(meetingId, false);

        if (string.IsNullOrWhiteSpace(location))
        {
            await StartGraphListenAsync(meetingId, callId, cancellationToken);
            return;
        }

        try
        {
            using var scope = _scopeFactory.CreateScope();
            var graph = scope.ServiceProvider.GetRequiredService<IGraphCalendarService>();
            var audio = await graph.DownloadRecordingAsync(location, accessToken, cancellationToken);
            if (audio is null || audio.Length == 0)
            {
                await StartGraphListenAsync(meetingId, callId, cancellationToken);
                return;
            }

            _logger.LogInformation(
                "Recorded {Bytes} bytes from meeting {MeetingId}: {Shape}",
                audio.Length,
                meetingId,
                DescribeAudio(audio));

            string text;
            try
            {
                var sttStarted = System.Diagnostics.Stopwatch.StartNew();
                text = await _speechService.SpeechToTextAsync(audio, "audio/wav", cancellationToken);
                _logger.LogInformation(
                    "STT for meeting {MeetingId} took {ElapsedMs}ms",
                    meetingId,
                    sttStarted.ElapsedMilliseconds);
            }
            catch (Exception ex)
            {
                _logger.LogWarning(
                    ex,
                    "Could not transcribe the learner's audio for meeting {MeetingId}. Saved copy: {Path}",
                    meetingId,
                    SaveRecordingForDiagnostics(meetingId, audio));
                await StartGraphListenAsync(meetingId, callId, cancellationToken);
                return;
            }

            if (string.IsNullOrWhiteSpace(text))
            {
                await StartGraphListenAsync(meetingId, callId, cancellationToken);
                return;
            }

            _logger.LogInformation("Learner said: {Text}", text);
            await HandleGraphSpokenTurnAsync(meetingId, callId, text, cancellationToken);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Could not handle the recorded audio for meeting {MeetingId}", meetingId);
            await StartGraphListenAsync(meetingId, callId, cancellationToken);
        }
    }

    private async Task HandleGraphSpokenTurnAsync(
        Guid meetingId,
        string callId,
        string text,
        CancellationToken cancellationToken)
    {
        var runtime = _runtimes.GetOrAdd(meetingId, _ => new CallRuntime());
        if (Interlocked.Exchange(ref runtime.Busy, 1) == 1)
        {
            return;
        }

        try
        {
            using var scope = _scopeFactory.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<WaiCoachDbContext>();
            var sessions = scope.ServiceProvider.GetRequiredService<IPracticeSessionService>();

            var meeting = await db.MeetingSchedules
                .Include(m => m.Scenario!)
                    .ThenInclude(s => s.Persona)
                .Include(m => m.PracticeSession)
                    .ThenInclude(s => s!.Messages)
                .SingleOrDefaultAsync(m => m.Id == meetingId, cancellationToken);

            if (meeting?.PracticeSession is null)
            {
                return;
            }

            if (runtime.CheckIn is { IsAwaitingAnswer: true } pendingCheckIn)
            {
                await HandleMeetingCheckInAnswerAsync(meeting, callId, pendingCheckIn, text, cancellationToken);
                return;
            }

            if (IsEndPhrase(text))
            {
                await HangUpMeetingCallAsync(callId, cancellationToken);
                return;
            }

            var llmStarted = System.Diagnostics.Stopwatch.StartNew();
            var (_, ai) = await sessions.ReplyToUserAsync(
                meeting.PracticeSession,
                text,
                spokenTurn: true,
                agenda: meeting.Agenda);
            _logger.LogInformation(
                "Spoken LLM for meeting {MeetingId} took {ElapsedMs}ms ({Chars} chars)",
                meetingId,
                llmStarted.ElapsedMilliseconds,
                ai.Message.Length);
            var voice = meeting.Scenario is null
                ? _speechOptions.VoiceName
                : _voiceResolver.Resolve(meeting.Scenario, meeting.Scenario.Persona);
            var playTask = PlayGraphPromptAsync(meeting.Id, callId, ai.Message, cancellationToken, voice);
            await db.SaveChangesAsync(cancellationToken);
            await playTask;
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed Graph spoken turn for meeting {MeetingId}", meetingId);
            await StartGraphListenAsync(meetingId, callId, cancellationToken);
        }
        finally
        {
            Interlocked.Exchange(ref runtime.Busy, 0);
        }
    }

    private async Task HangUpMeetingCallAsync(string? callId, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(callId)
            || string.Equals(callId, LiveWorkerJoinMarker, StringComparison.OrdinalIgnoreCase))
        {
            return;
        }

        try
        {
            using var scope = _scopeFactory.CreateScope();
            var graph = scope.ServiceProvider.GetRequiredService<IGraphCalendarService>();
            await graph.HangUpCallAsync(callId, cancellationToken);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Graph hang up failed for call {CallId}", callId);
        }

        if (_client is not null)
        {
            try
            {
                await _client.GetCallConnection(callId).HangUpAsync(true);
            }
            catch (Exception ex)
            {
                _logger.LogDebug(ex, "ACS hang up skipped for call {CallId}", callId);
            }
        }
    }

    private async Task<Guid?> FindMeetingIdByCallAsync(string? callId, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(callId))
        {
            return null;
        }

        using var scope = _scopeFactory.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<WaiCoachDbContext>();
        return await db.MeetingSchedules
            .AsNoTracking()
            .Where(m => m.AcsCallConnectionId == callId)
            .Select(m => (Guid?)m.Id)
            .FirstOrDefaultAsync(cancellationToken);
    }

    private string RequireCallbackBaseUrl()
    {
        if (!_graphOptions.Enabled)
        {
            throw new InvalidOperationException(
                "Microsoft Graph is disabled. Set MicrosoftGraph:Enabled to true so the AI can call into Teams.");
        }

        var callbackBase = ResolveCallbackBaseUrl();
        if (string.IsNullOrWhiteSpace(callbackBase))
        {
            throw new InvalidOperationException(
                "Set MicrosoftGraph:CallbackBaseUrl (or AzureCommunication:CallbackBaseUrl) to a public HTTPS tunnel " +
                "that forwards to the API (ngrok http 5288). Graph uses it to tell us when the AI has joined.");
        }

        return callbackBase;
    }

    /// <summary>
    /// Clears the stored call id before hanging up, so the terminate callback for the old
    /// call no longer matches the meeting and cannot complete it while we start a new call.
    /// </summary>
    private async Task DropPreviousCallAsync(
        WaiCoachDbContext db,
        MeetingSchedule meeting,
        CancellationToken cancellationToken)
    {
        var previousCallId = meeting.AcsCallConnectionId;
        if (string.IsNullOrWhiteSpace(previousCallId))
        {
            return;
        }

        meeting.AcsCallConnectionId = null;
        await db.SaveChangesAsync(cancellationToken);

        if (_runtimes.TryRemove(meeting.Id, out var runtime) && runtime.Speech is not null)
        {
            await runtime.Speech.DisposeAsync();
        }

        await HangUpMeetingCallAsync(previousCallId, cancellationToken);
    }

    private string? ResolveCallbackBaseUrl()
    {
        var candidate = FirstEmail(_graphOptions.CallbackBaseUrl, _acs.CallbackBaseUrl);
        if (string.IsNullOrWhiteSpace(candidate)
            || candidate.Contains("abc123", StringComparison.OrdinalIgnoreCase)
            || candidate.Contains("your-public", StringComparison.OrdinalIgnoreCase)
            || candidate.Contains("localhost", StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }

        return candidate;
    }

    /// <summary>
    /// Names the container Graph handed us and, for RIFF/WAVE, its sample format. A recording
    /// that is not 16 kHz 16-bit mono PCM will not transcribe.
    /// </summary>
    private static string DescribeAudio(byte[] audio)
    {
        if (audio.Length >= 44
            && audio[0] == (byte)'R' && audio[1] == (byte)'I'
            && audio[2] == (byte)'F' && audio[3] == (byte)'F')
        {
            var channels = BitConverter.ToUInt16(audio, 22);
            var sampleRate = BitConverter.ToUInt32(audio, 24);
            var bits = BitConverter.ToUInt16(audio, 34);
            return $"RIFF/WAVE {sampleRate}Hz {bits}-bit {channels}ch";
        }

        var head = string.Join(' ', audio.Take(8).Select(b => b.ToString("X2")));
        return $"unknown container, first bytes {head}";
    }

    private string SaveRecordingForDiagnostics(Guid meetingId, byte[] audio)
    {
        try
        {
            var directory = Path.Combine(Path.GetTempPath(), "waicoach-recordings");
            Directory.CreateDirectory(directory);
            var path = Path.Combine(
                directory,
                $"{meetingId:N}-{DateTime.UtcNow:yyyyMMdd-HHmmss}.bin");
            File.WriteAllBytes(path, audio);
            return path;
        }
        catch (Exception ex)
        {
            _logger.LogDebug(ex, "Could not save the recording for diagnostics.");
            return "(not saved)";
        }
    }

    private static bool IsCallGone(Exception ex)
        => ex.Message.Contains("Call not found", StringComparison.OrdinalIgnoreCase)
            || ex.Message.Contains("8522", StringComparison.Ordinal);

    private static string? ExtractCallId(string? resourceUrl)
    {
        if (string.IsNullOrWhiteSpace(resourceUrl))
        {
            return null;
        }

        var match = Regex.Match(resourceUrl, @"calls/([^/]+)", RegexOptions.IgnoreCase);
        return match.Success ? match.Groups[1].Value : null;
    }

    private static string? ReadString(JsonElement element, string name)
        => element.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String
            ? value.GetString()
            : null;

    private static async Task EnsureSessionAsync(
        MeetingSchedule meeting,
        IPracticeSessionService sessions,
        CancellationToken cancellationToken)
    {
        if (meeting.SessionId is not null)
        {
            return;
        }

        var session = await sessions.CreateWithOpeningAsync(
            meeting.UserId,
            meeting.Scenario,
            cancellationToken,
            spokenTurn: true,
            agenda: meeting.Agenda);
        meeting.SessionId = session.Id;
        meeting.Status = "InProgress";
        meeting.UpdatedAt = DateTime.UtcNow;
        meeting.PracticeSession = session;
    }

    private static int EstimateWavDurationSeconds(byte[] audio)
    {
        if (audio.Length < 44)
        {
            return 1;
        }

        return Math.Max(1, (int)Math.Ceiling((audio.Length - 44) / 32000.0));
    }

    private static Guid? TryParseMeetingId(string? operationContext, string? correlationId)
    {
        if (Guid.TryParse(operationContext, out var fromContext))
        {
            return fromContext;
        }

        return Guid.TryParse(correlationId, out var fromCorrelation) ? fromCorrelation : null;
    }

    private int CheckInExtensionMinutes => Math.Clamp(_graphOptions.MeetingCheckInExtensionMinutes, 1, 30);

    /// <summary>
    /// Role-play 1:1 calls only. Interviews and disabled settings get no check-in.
    /// </summary>
    private MeetingCheckIn? CreateMeetingCheckIn(MeetingSchedule meeting)
    {
        if (!_graphOptions.MeetingCheckInEnabled
            || ScenarioPracticeTypes.IsInterview(meeting.Scenario?.PracticeType))
        {
            return null;
        }

        return new MeetingCheckIn(
            MeetingScheduleMapper.ScheduledEndUtc(meeting, _graphOptions.DefaultMeetingDurationMinutes),
            TimeSpan.FromMinutes(CheckInExtensionMinutes),
            Math.Clamp(_graphOptions.MeetingCheckInMaxExtensions, 0, 12),
            TimeSpan.FromSeconds(Math.Clamp(_graphOptions.MeetingCheckInAnswerTimeoutSeconds, 15, 120)));
    }

    /// <summary>
    /// Runs when the coach is about to listen again. Asks the question, or ends the call, when due.
    /// Returns true when it used this turn, so the caller should not start listening.
    /// </summary>
    private async Task<bool> TryRunMeetingCheckInAtIdleAsync(
        Guid meetingId,
        string callId,
        CallRuntime runtime,
        CancellationToken cancellationToken)
    {
        var checkIn = runtime.CheckIn;
        if (checkIn is null
            || Volatile.Read(ref runtime.Busy) == 1
            || Volatile.Read(ref runtime.Listening) == 1)
        {
            return false;
        }

        var action = checkIn.Tick(DateTime.UtcNow);
        if (action == CheckInAction.None)
        {
            return false;
        }

        // Same turn lock as learner replies, so the question never overlaps the coach's own reply.
        if (Interlocked.Exchange(ref runtime.Busy, 1) == 1)
        {
            return false;
        }

        try
        {
            var voice = await ResolveMeetingVoiceAsync(meetingId, cancellationToken);
            switch (action)
            {
                case CheckInAction.AskToContinue:
                    _logger.LogInformation(
                        "Scheduled time has passed on the 1:1 call for meeting {MeetingId}; asking whether to continue.",
                        meetingId);
                    checkIn.MarkAsked(DateTime.UtcNow);
                    await PlayGraphPromptAsync(
                        meetingId,
                        callId,
                        CheckInPrompts.Ask(CheckInExtensionMinutes),
                        cancellationToken,
                        voice);
                    return true;

                case CheckInAction.EndForTimeLimit:
                    _logger.LogInformation("Check-in extensions used up for meeting {MeetingId}; ending the call.", meetingId);
                    await EndMeetingCheckInCallAsync(meetingId, callId, CheckInPrompts.TimeLimit, voice, cancellationToken);
                    return true;

                default:
                    _logger.LogInformation("No answer to the check-in for meeting {MeetingId}; ending the call.", meetingId);
                    await EndMeetingCheckInCallAsync(meetingId, callId, CheckInPrompts.NoAnswer, voice, cancellationToken);
                    return true;
            }
        }
        finally
        {
            Interlocked.Exchange(ref runtime.Busy, 0);
        }
    }

    /// <summary>Handles the learner's reply while a question is pending. The caller holds the turn lock.</summary>
    private async Task HandleMeetingCheckInAnswerAsync(
        MeetingSchedule meeting,
        string callId,
        MeetingCheckIn checkIn,
        string text,
        CancellationToken cancellationToken)
    {
        var voice = meeting.Scenario is null
            ? _speechOptions.VoiceName
            : _voiceResolver.Resolve(meeting.Scenario, meeting.Scenario.Persona);

        switch (checkIn.Answer(text, DateTime.UtcNow))
        {
            case CheckInAnswer.Continue:
                _logger.LogInformation(
                    "Learner chose to continue after the scheduled end for meeting {MeetingId} (extension {Count}).",
                    meeting.Id,
                    checkIn.ExtensionsGranted);
                await PlayGraphPromptAsync(meeting.Id, callId, CheckInPrompts.Extended(CheckInExtensionMinutes), cancellationToken, voice);
                return;

            case CheckInAnswer.Unclear:
                checkIn.MarkAsked(DateTime.UtcNow);
                await PlayGraphPromptAsync(meeting.Id, callId, CheckInPrompts.AskAgain(CheckInExtensionMinutes), cancellationToken, voice);
                return;

            default:
                _logger.LogInformation("Learner chose to end after the scheduled time for meeting {MeetingId}.", meeting.Id);
                await EndMeetingCheckInCallAsync(meeting.Id, callId, CheckInPrompts.Goodbye, voice, cancellationToken);
                return;
        }
    }

    /// <summary>
    /// Speaks a closing line, waits for Graph to finish playing it, then hangs up. Completion and
    /// feedback run when Graph reports the call terminated, the same as a normal goodbye.
    /// </summary>
    private async Task EndMeetingCheckInCallAsync(
        Guid meetingId,
        string callId,
        string text,
        string voice,
        CancellationToken cancellationToken)
    {
        await PlayGraphPromptAsync(meetingId, callId, text, cancellationToken, voice);

        // Graph plays the prompt asynchronously. Estimate its length (about 12 characters per second) so
        // the hang-up does not cut off the closing line.
        var playSeconds = Math.Max(2, text.Length / 12.0) + 1;
        await Task.Delay(TimeSpan.FromSeconds(playSeconds), cancellationToken);
        await HangUpMeetingCallAsync(callId, cancellationToken);
    }

    private void ScheduleListenWatchdog(Guid meetingId, string callId, int generation, int extraSeconds = 0)
    {
        var waitSeconds = Math.Clamp(_graphOptions.MaxTurnSeconds, 1, 60)
            + Math.Clamp(_graphOptions.StartSilenceSeconds, 1, 30)
            + Math.Clamp(extraSeconds, 0, 120)
            + 5;
        _ = Task.Run(async () =>
        {
            try
            {
                await Task.Delay(TimeSpan.FromSeconds(waitSeconds)).ConfigureAwait(false);
                if (!_runtimes.TryGetValue(meetingId, out var runtime))
                {
                    return;
                }

                if (Volatile.Read(ref runtime.ListenGeneration) != generation
                    || Volatile.Read(ref runtime.Listening) != 1)
                {
                    return;
                }

                if (_twoWayCalls.TryGetValue(callId, out var live) && !live)
                {
                    return;
                }

                _logger.LogWarning(
                    "Graph listen timed out for meeting {MeetingId}; starting another listen so the coach can keep the conversation going.",
                    meetingId);
                Interlocked.Exchange(ref runtime.Listening, 0);
                await StartGraphListenAsync(meetingId, callId, CancellationToken.None).ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                _logger.LogDebug(ex, "Listen watchdog failed for meeting {MeetingId}.", meetingId);
            }
        });
    }

    private static bool IsFinishedRecordStatus(string? status)
        => status is not null
           && (status.Equals("failed", StringComparison.OrdinalIgnoreCase)
               || status.Equals("timeout", StringComparison.OrdinalIgnoreCase)
               || status.Equals("cancelled", StringComparison.OrdinalIgnoreCase)
               || status.Equals("canceled", StringComparison.OrdinalIgnoreCase));

    private static bool IsEndPhrase(string text)
    {
        var value = text.Trim().ToLowerInvariant().TrimEnd('.', '!', '?');
        return EndPhrases.Any(p =>
            value.Equals(p, StringComparison.Ordinal)
            || value.EndsWith(" " + p, StringComparison.Ordinal));
    }

    private static string? FirstEmail(params string?[] values)
        => values.FirstOrDefault(v => !string.IsNullOrWhiteSpace(v))?.Trim();

    private async Task<string> ResolveMeetingVoiceAsync(Guid meetingId, CancellationToken cancellationToken)
    {
        using var scope = _scopeFactory.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<WaiCoachDbContext>();
        var meeting = await db.MeetingSchedules
            .AsNoTracking()
            .Include(m => m.Scenario!)
                .ThenInclude(s => s.Persona)
            .FirstOrDefaultAsync(m => m.Id == meetingId, cancellationToken);

        return meeting?.Scenario is { } scenario
            ? _voiceResolver.Resolve(scenario, scenario.Persona)
            : _speechOptions.VoiceName;
    }

    private static string TrimBase(string url) => url.TrimEnd('/');

    private static Uri ToWebSocketUri(string httpsUrl)
    {
        var uri = new Uri(httpsUrl);
        var builder = new UriBuilder(uri)
        {
            Scheme = uri.Scheme == Uri.UriSchemeHttps ? "wss" : "ws"
        };
        return builder.Uri;
    }

    private sealed class CallRuntime
    {
        public StreamingSpeechSession? Speech;
        public int Busy;
        public int OpeningPlayed;
        public int Listening;
        public int ListenSkipLogged;
        public int TwoWayAudio;
        public int TwoWayRingStarted;
        public int CombinedPlayListen;
        public int ListenGeneration;
        /// <summary>Continue-after-scheduled-end state for this 1:1 call. Null when not applicable.</summary>
        public MeetingCheckIn? CheckIn;
    }
}
