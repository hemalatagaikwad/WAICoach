using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using WaiCoach.Api.Data;
using WaiCoach.Api.DTOs;
using WaiCoach.Api.Entities;
using WaiCoach.Api.Options;
using WaiCoach.Api.Services;

namespace WaiCoach.Api.Controllers;

[ApiController]
[Route("api/meetings")]
public class MeetingSchedulesController : ControllerBase
{
    private readonly WaiCoachDbContext _db;
    private readonly IGraphCalendarService _calendarService;
    private readonly IPracticeSessionService _practiceSessionService;
    private readonly IMeetingVoiceCallService _voiceCallService;
    private readonly IPostMeetingFeedbackNotifier _feedbackNotifier;
    private readonly ILiveMediaWorkerNotifier _liveWorker;
    private readonly AppOptions _appOptions;
    private readonly MicrosoftGraphOptions _graphOptions;
    private readonly ILogger<MeetingSchedulesController> _logger;
    private readonly IMeetingJoinGate _joinGate;

    public MeetingSchedulesController(
        WaiCoachDbContext db,
        IGraphCalendarService calendarService,
        IPracticeSessionService practiceSessionService,
        IMeetingVoiceCallService voiceCallService,
        IPostMeetingFeedbackNotifier feedbackNotifier,
        ILiveMediaWorkerNotifier liveWorker,
        IOptions<AppOptions> appOptions,
        IOptions<MicrosoftGraphOptions> graphOptions,
        ILogger<MeetingSchedulesController> logger,
        IMeetingJoinGate joinGate)
    {
        _joinGate = joinGate;
        _db = db;
        _calendarService = calendarService;
        _practiceSessionService = practiceSessionService;
        _voiceCallService = voiceCallService;
        _feedbackNotifier = feedbackNotifier;
        _liveWorker = liveWorker;
        _appOptions = appOptions.Value;
        _graphOptions = graphOptions.Value;
        _logger = logger;
    }

    [HttpGet]
    public async Task<ActionResult<List<MeetingScheduleDto>>> GetAll(
        [FromQuery] Guid? userId,
        CancellationToken cancellationToken)
    {
        var query = _db.MeetingSchedules
            .AsNoTracking()
            .Include(x => x.Scenario)
            .Include(x => x.User)
            .Include(x => x.PracticeSession)
                .ThenInclude(s => s!.Feedback)
            .AsQueryable();

        if (userId is not null && userId != Guid.Empty)
        {
            query = query.Where(x => x.UserId == userId);
        }

        var meetings = await query
            .OrderByDescending(x => x.ScheduledAt)
            .ToListAsync(cancellationToken);

        return Ok(meetings.Select(ToDto).ToList());
    }

    [HttpGet("active")]
    public async Task<ActionResult<MeetingScheduleDto>> GetActive(CancellationToken cancellationToken)
    {
        var meeting = await _db.MeetingSchedules
            .AsNoTracking()
            .Include(x => x.Scenario)
            .Include(x => x.User)
            .Include(x => x.PracticeSession)
                .ThenInclude(s => s!.Feedback)
            .Where(x => x.Status != "Completed")
            .OrderByDescending(x => x.UpdatedAt)
            .ThenByDescending(x => x.CreatedAt)
            .FirstOrDefaultAsync(cancellationToken);

        if (meeting is null)
        {
            return NotFound(new { message = "No active meeting was found." });
        }

        return Ok(ToDto(meeting));
    }

    [HttpPost]
    public async Task<ActionResult<MeetingScheduleDto>> Create(
        [FromBody] ScheduleMeetingRequest request,
        CancellationToken cancellationToken)
    {
        if (!ModelState.IsValid)
        {
            return ValidationProblem(ModelState);
        }

        var scenario = await _db.Scenarios.SingleOrDefaultAsync(x => x.Id == request.ScenarioId, cancellationToken);
        if (scenario is null)
        {
            return NotFound(new { message = "Scenario not found." });
        }

        if (!string.Equals(scenario.Status, "Active", StringComparison.OrdinalIgnoreCase))
        {
            return BadRequest(new { message = "Only an active scenario can be selected for a meeting." });
        }

        var user = await _db.Users.SingleOrDefaultAsync(x => x.Id == request.UserId, cancellationToken);
        if (user is null)
        {
            return NotFound(new { message = "User not found." });
        }

        var meetingId = Guid.NewGuid();
        var meeting = new MeetingSchedule
        {
            Id = meetingId,
            Title = request.Title.Trim(),
            ScheduledAt = request.ScheduledAt,
            ScenarioId = request.ScenarioId,
            UserId = request.UserId,
            AttendeeEmail = request.AttendeeEmail?.Trim(),
            Agenda = NormalizeAgenda(request.Agenda),
            Status = "Scheduled",
            CreatedAt = DateTime.UtcNow,
            OrganizerEmail = FirstNonEmpty(_graphOptions.MeetingOrganizerUserEmail, user.Email)
        };

        if (!string.IsNullOrEmpty(meeting.OrganizerEmail))
        {
            try
            {
                var eventDescription = $"Coaching session for scenario: {scenario.Name}";
                var appJoinUrl = _appOptions.BuildMeetingJoinUrl(meeting.Id);
                var calendar = await _calendarService.CreateCalendarEventAsync(
                    meeting.OrganizerEmail,
                    meeting.Title,
                    eventDescription,
                    meeting.ScheduledAt,
                    request.AttendeeEmail,
                    appJoinUrl,
                    user.Name,
                    scenario.DurationMinutes,
                    user.Email,
                    meeting.Agenda,
                    cancellationToken);

                meeting.CalendarEventId = calendar.EventId;
                meeting.OnlineMeetingId = calendar.OnlineMeetingId;
                if (TeamsMeetingUrls.IsNativeTeamsJoinUrl(calendar.JoinUrl))
                {
                    meeting.JoinUrl = calendar.JoinUrl;
                }

                if (!string.IsNullOrEmpty(calendar.EventId))
                {
                    _logger.LogInformation(
                        "Created Teams online meeting {CalendarEventId} for meeting {MeetingId}",
                        calendar.EventId,
                        meeting.Id);
                }
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Failed to create calendar event for meeting {MeetingId}", meeting.Id);
            }
        }

        meeting.JoinUrl ??= _appOptions.BuildMeetingJoinUrl(meeting.Id);

        _db.MeetingSchedules.Add(meeting);
        await _db.SaveChangesAsync(cancellationToken);

        var loaded = await LoadMeetingAsync(meeting.Id, cancellationToken);
        return CreatedAtAction(nameof(GetById), new { id = meeting.Id }, ToDto(loaded!));
    }

    /// <summary>
    /// Changes the date and time of a scheduled meeting and the linked Teams calendar event.
    /// The meeting id, join URL, and online meeting stay the same.
    /// </summary>
    [HttpPut("{id:guid}")]
    public async Task<ActionResult<MeetingScheduleDto>> Reschedule(
        Guid id,
        [FromBody] RescheduleMeetingRequest request,
        CancellationToken cancellationToken)
    {
        if (!ModelState.IsValid)
        {
            return ValidationProblem(ModelState);
        }

        var meeting = await _db.MeetingSchedules
            .Include(x => x.Scenario)
            .Include(x => x.User)
            .Include(x => x.PracticeSession)
                .ThenInclude(s => s!.Feedback)
            .SingleOrDefaultAsync(x => x.Id == id, cancellationToken);

        if (meeting is null)
        {
            return NotFound(new { message = "Meeting not found." });
        }

        var scheduledAt = GraphCalendarClock.AsUtc(request.ScheduledAt);
        var blockReason = MeetingRescheduleRules.BlockReason(meeting, scheduledAt, DateTime.UtcNow);
        if (blockReason is not null)
        {
            return BadRequest(new { message = blockReason });
        }

        if (GraphCalendarClock.SameMinute(meeting.ScheduledAt, scheduledAt))
        {
            return Ok(ToDto(meeting));
        }

        var calendarOwner = meeting.CalendarOwnerEmail();
        if (!string.IsNullOrWhiteSpace(meeting.CalendarEventId)
            && string.IsNullOrWhiteSpace(calendarOwner))
        {
            return BadRequest(new
            {
                message = "This meeting has a Teams calendar event, but no organizer mailbox is stored, so the time cannot be changed."
            });
        }

        var previousScheduledAt = meeting.ScheduledAt;
        var calendarUpdated = false;
        if (!string.IsNullOrWhiteSpace(calendarOwner))
        {
            var calendar = await _calendarService.UpdateCalendarEventTimeAsync(
                calendarOwner,
                meeting.CalendarEventId,
                scheduledAt,
                meeting.Scenario?.DurationMinutes,
                cancellationToken);
            if (!calendar.Succeeded)
            {
                return StatusCode(StatusCodes.Status502BadGateway, new
                {
                    message = calendar.ErrorMessage
                        ?? "The Teams calendar event could not be updated, so the meeting time was not changed."
                });
            }

            calendarUpdated = !calendar.Skipped;
        }

        meeting.ScheduledAt = scheduledAt;
        meeting.UpdatedAt = DateTime.UtcNow;

        try
        {
            await _db.SaveChangesAsync(cancellationToken);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to save the new time for meeting {MeetingId}", meeting.Id);
            var calendarRestored = true;
            if (calendarUpdated && !string.IsNullOrWhiteSpace(calendarOwner))
            {
                var restored = await _calendarService.UpdateCalendarEventTimeAsync(
                    calendarOwner,
                    meeting.CalendarEventId,
                    previousScheduledAt,
                    meeting.Scenario?.DurationMinutes,
                    cancellationToken);
                calendarRestored = restored.Succeeded;
                if (!calendarRestored)
                {
                    _logger.LogError(
                        "Calendar event {EventId} stayed at the new time after the database save failed for meeting {MeetingId}.",
                        meeting.CalendarEventId,
                        meeting.Id);
                }
            }

            return StatusCode(StatusCodes.Status500InternalServerError, new
            {
                message = !calendarUpdated
                    ? "The meeting time could not be saved."
                    : calendarRestored
                        ? "The meeting time could not be saved. The Teams calendar event was restored to the previous time."
                        : "The meeting time could not be saved. Check the Teams calendar because it may still show the new time."
            });
        }

        var loaded = await LoadMeetingAsync(meeting.Id, cancellationToken);
        return Ok(ToDto(loaded!));
    }

    [HttpGet("{id:guid}")]
    public async Task<ActionResult<MeetingScheduleDto>> GetById(Guid id, CancellationToken cancellationToken)
    {
        var meeting = await LoadMeetingAsync(id, cancellationToken);
        if (meeting is null)
        {
            return NotFound(new { message = "Meeting not found." });
        }

        return Ok(ToDto(meeting));
    }

    /// <summary>
    /// Real join-live status. Poll this while joining instead of guessing progress from elapsed time.
    /// </summary>
    [HttpGet("{id:guid}/join-status")]
    public async Task<ActionResult<JoinStatusDto>> GetJoinStatus(Guid id, CancellationToken cancellationToken)
    {
        var meeting = await LoadMeetingAsync(id, cancellationToken);
        if (meeting is null)
        {
            return NotFound(new { message = "Meeting not found." });
        }

        var dtoMeeting = ToDto(meeting);
        var joinInProgress = _joinGate.IsJoining(id);

        LiveMediaSnapshot? snapshot = null;
        bool? liveConfigured = null;
        try
        {
            snapshot = await _liveWorker.GetSnapshotAsync(cancellationToken);
            liveConfigured = await _liveWorker.IsLiveMediaConfiguredAsync(cancellationToken);
        }
        catch (Exception ex)
        {
            _logger.LogDebug(ex, "Join status could not read live media worker for meeting {MeetingId}", id);
        }

        var isThisMeeting = snapshot is not null
            && (snapshot.MeetingId == id || snapshot.LastMeetingId == id);
        var liveAttached = snapshot?.Attached == true
            && snapshot.Established
            && isThisMeeting;
        var workerJoining = snapshot?.Joining == true && isThisMeeting;

        string stage;
        if (string.Equals(dtoMeeting.Status, "Completed", StringComparison.OrdinalIgnoreCase))
        {
            stage = MeetingJoinState.StageEnded;
        }
        else if (dtoMeeting.TwoWayPeerCall)
        {
            stage = MeetingJoinState.StageOneToOneCall;
        }
        else if (liveAttached)
        {
            stage = MeetingJoinState.StageLiveAudioAttached;
        }
        else if (joinInProgress)
        {
            // Only the server knows whether it will use live audio or the 1:1 fallback.
            stage = liveConfigured == false
                ? MeetingJoinState.StageStartingOneToOneCall
                : MeetingJoinState.StageConnectingLiveAudio;
        }
        else if (workerJoining)
        {
            stage = MeetingJoinState.StageConnectingLiveAudio;
        }
        else if (!string.IsNullOrWhiteSpace(dtoMeeting.AcsCallConnectionId))
        {
            stage = MeetingJoinState.StageInMeeting;
        }
        else if (dtoMeeting.SessionId is not null
            || string.Equals(dtoMeeting.Status, "InProgress", StringComparison.OrdinalIgnoreCase))
        {
            stage = MeetingJoinState.StageStartingCoachSession;
        }
        else
        {
            stage = MeetingJoinState.StageNotJoined;
        }

        return Ok(new JoinStatusDto
        {
            Meeting = dtoMeeting,
            Stage = stage,
            JoinInProgress = joinInProgress,
            LiveConfigured = liveConfigured,
            LiveWorker = snapshot is null
                ? null
                : new LiveWorkerStatusDto
                {
                    Attached = snapshot.Attached,
                    Established = snapshot.Established,
                    Joining = snapshot.Joining,
                    MeetingId = snapshot.MeetingId,
                    LastMeetingId = snapshot.LastMeetingId,
                    LastCallState = snapshot.LastCallState,
                },
        });
    }

    /// <summary>
    /// Learner join: starts a coaching session (AI opening) if needed and returns session + Teams join URL.
    /// </summary>
    [HttpPost("{id:guid}/join")]
    public async Task<ActionResult<MeetingScheduleDto>> JoinMeeting(
        Guid id,
        [FromQuery] Guid? userId,
        CancellationToken cancellationToken)
    {
        var meeting = await _db.MeetingSchedules
            .Include(x => x.Scenario)
            .Include(x => x.User)
            .SingleOrDefaultAsync(x => x.Id == id, cancellationToken);

        if (meeting is null)
        {
            return NotFound(new { message = "Meeting not found." });
        }

        var requester = RequestUser.Resolve(Request, userId);
        if (meeting.UserId != requester)
        {
            return StatusCode(StatusCodes.Status403Forbidden, new { message = "This meeting is assigned to a different learner." });
        }

        if (string.Equals(meeting.Status, "Completed", StringComparison.OrdinalIgnoreCase))
        {
            return Ok(ToDto(meeting));
        }

        try
        {
            await EnsureCoachingSessionAsync(meeting, cancellationToken);
        }
        catch (ClaudeApiException ex)
        {
            _logger.LogError(ex, "Failed to start coaching session for meeting {MeetingId}", id);
            return StatusCode(502, new { message = "Unable to start conversation with AI customer.", detail = ex.Message });
        }

        await _db.SaveChangesAsync(cancellationToken);
        var updated = await LoadMeetingAsync(meeting.Id, cancellationToken);
        return Ok(ToDto(updated!));
    }

    [HttpPost("{id:guid}/start")]
    public async Task<ActionResult<MeetingScheduleDto>> StartMeeting(Guid id, CancellationToken cancellationToken)
    {
        var meeting = await _db.MeetingSchedules
            .Include(x => x.Scenario)
            .Include(x => x.User)
            .SingleOrDefaultAsync(x => x.Id == id, cancellationToken);

        if (meeting is null)
        {
            return NotFound(new { message = "Meeting not found." });
        }

        try
        {
            await EnsureCoachingSessionAsync(meeting, cancellationToken);
        }
        catch (ClaudeApiException ex)
        {
            _logger.LogError(ex, "Failed to start coaching session for meeting {MeetingId}", id);
            return StatusCode(502, new { message = "Unable to start conversation with AI customer.", detail = ex.Message });
        }

        await _db.SaveChangesAsync(cancellationToken);
        var updated = await LoadMeetingAsync(meeting.Id, cancellationToken);
        return Ok(ToDto(updated!));
    }

    [HttpPost("{id:guid}/complete")]
    public async Task<ActionResult<MeetingScheduleDto>> CompleteMeeting(Guid id, CancellationToken cancellationToken)
    {
        var meeting = await _db.MeetingSchedules
            .Include(x => x.Scenario)
            .Include(x => x.User)
            .SingleOrDefaultAsync(x => x.Id == id, cancellationToken);

        if (meeting is null)
        {
            return NotFound(new { message = "Meeting not found." });
        }

        if (meeting.SessionId is null)
        {
            return BadRequest(new { message = "This meeting does not have an active coaching session. Join or Start first." });
        }

        var session = await _db.PracticeSessions
            .Include(s => s.Scenario)
            .Include(s => s.Messages)
            .Include(s => s.Feedback)
            .SingleOrDefaultAsync(x => x.Id == meeting.SessionId, cancellationToken);

        var feedbackAlreadyExisted = session?.Feedback is not null;
        FeedbackDto? generatedFeedback = null;
        var hasLearnerUtterance = session is not null
            && PracticeSessionService.HasLearnerUtterance(
                session.Messages.Count > 0
                    ? session.Messages
                    : await _db.ConversationMessages
                        .Where(m => m.SessionId == session.Id)
                        .ToListAsync(cancellationToken));

        if (session is not null && session.Feedback is null && hasLearnerUtterance)
        {
            try
            {
                generatedFeedback = await _practiceSessionService.CompleteWithFeedbackAsync(session, cancellationToken);
            }
            catch (ClaudeApiException ex)
            {
                _logger.LogError(ex, "Failed to generate feedback for meeting {MeetingId}", id);
                return StatusCode(502, new { message = "Unable to generate feedback.", detail = ex.Message });
            }
        }
        else if (session is not null && session.Feedback is null)
        {
            _logger.LogWarning(
                "Completing meeting {MeetingId} without feedback because session {SessionId} has no learner messages.",
                id,
                session.Id);
            session.Status = "Completed";
            session.EndedAt = DateTime.UtcNow;
        }

        meeting.Status = "Completed";
        meeting.UpdatedAt = DateTime.UtcNow;
        await _db.SaveChangesAsync(cancellationToken);

        // The coach may still be in the Teams meeting. Leave it now, after the completion is saved,
        // so Teams stops showing the meeting as started.
        await HangUpAttachedCallAsync(meeting, cancellationToken);

        var feedbackToNotify = generatedFeedback ?? session?.Feedback?.ToDto();
        if (feedbackToNotify is not null && generatedFeedback is not null)
        {
            try
            {
                _logger.LogInformation(
                    "Sending post-meeting notifications for meeting {MeetingId} session {SessionId}.",
                    meeting.Id,
                    feedbackToNotify.SessionId);
                var isLiveJoin = MeetingVoiceCallService.IsLiveWorkerJoinMarker(meeting.AcsCallConnectionId);
                await _feedbackNotifier.NotifyAsync(
                    PostMeetingFeedbackContext.ForMeeting(meeting, feedbackToNotify, isLiveJoin),
                    cancellationToken);
            }
            catch (Exception ex)
            {
                _logger.LogWarning(
                    ex,
                    "Feedback was saved but post-meeting notifications failed for meeting {MeetingId}",
                    meeting.Id);
            }
        }
        else if (feedbackToNotify is not null && feedbackAlreadyExisted)
        {
            _logger.LogInformation(
                "Skipping duplicate post-meeting notifications for meeting {MeetingId}; they were sent when the session completed.",
                meeting.Id);
        }

        var updated = await LoadMeetingAsync(meeting.Id, cancellationToken);
        return Ok(ToDto(updated!));
    }

    /// <summary>
    /// Joins the scheduled Teams meeting as the WAI Coach calling bot.
    /// </summary>
    [HttpPost("{id:guid}/connect-ai")]
    public async Task<ActionResult<MeetingScheduleDto>> ConnectAi(
        Guid id,
        CancellationToken cancellationToken)
    {
        try
        {
            var meeting = await _voiceCallService.ConnectAsync(id, force: true, cancellationToken);
            return Ok(ToDto(meeting));
        }
        catch (KeyNotFoundException)
        {
            return NotFound(new { message = "Meeting not found." });
        }
        catch (InvalidOperationException ex)
        {
            return BadRequest(new { message = ex.Message });
        }
    }

    /// <summary>
    /// Rings the learner in Teams as a 1:1 call. A peer-to-peer call lets the coach hear the
    /// learner, so the conversation is two-way voice instead of the meeting's one-way audio.
    /// </summary>
    [HttpPost("{id:guid}/call-learner")]
    public async Task<ActionResult<MeetingScheduleDto>> CallLearner(
        Guid id,
        CancellationToken cancellationToken)
    {
        try
        {
            var meeting = await _voiceCallService.CallLearnerAsync(id, cancellationToken);
            return Ok(ToDto(meeting));
        }
        catch (KeyNotFoundException)
        {
            return NotFound(new { message = "Meeting not found." });
        }
        catch (InvalidOperationException ex)
        {
            return BadRequest(new { message = ex.Message });
        }
    }

    /// <summary>
    /// Starts the coaching session and tries live meeting audio so the coach can hear and reply
    /// inside the Teams meeting. When live media cannot attach, rings the learner on a real-time
    /// one-to-one Teams call instead of a speak-only meeting join.
    /// </summary>
    [HttpPost("{id:guid}/join-live")]
    public async Task<ActionResult<MeetingScheduleDto>> JoinLive(
        Guid id,
        CancellationToken cancellationToken)
    {
        // A double-click or retry while a join is running gets a clear 409 instead of a second join.
        using var joinLock = _joinGate.TryEnter(id);
        if (joinLock is null)
        {
            return Conflict(new
            {
                code = "join_in_progress",
                message = "This meeting is already connecting. Please wait a moment.",
                traceId = HttpContext.TraceIdentifier,
            });
        }

        using var logScope = _logger.BeginScope(new Dictionary<string, object?>
        {
            ["MeetingId"] = id,
            ["TraceId"] = HttpContext.TraceIdentifier,
        });

        var stopwatch = System.Diagnostics.Stopwatch.StartNew();
        var result = await JoinLiveCoreAsync(id, cancellationToken);
        var statusCode = (result.Result as ObjectResult)?.StatusCode ?? StatusCodes.Status200OK;
        _logger.LogInformation(
            "Live join finished with HTTP {StatusCode} in {ElapsedMs} ms.",
            statusCode,
            stopwatch.ElapsedMilliseconds);
        return result;
    }

    private async Task<ActionResult<MeetingScheduleDto>> JoinLiveCoreAsync(
        Guid id,
        CancellationToken cancellationToken)
    {
        var meeting = await _db.MeetingSchedules
            .Include(x => x.Scenario)
            .Include(x => x.User)
            .SingleOrDefaultAsync(x => x.Id == id, cancellationToken);

        if (meeting is null)
        {
            return NotFound(new { message = "Meeting not found." });
        }

        if (string.Equals(meeting.Status, "Completed", StringComparison.OrdinalIgnoreCase))
        {
            return Ok(ToDto(meeting));
        }

        try
        {
            await EnsureCoachingSessionAsync(meeting, cancellationToken);
            await _db.SaveChangesAsync(cancellationToken);
        }
        catch (ClaudeApiException ex)
        {
            _logger.LogError(ex, "Failed to start coaching session for live join on meeting {MeetingId}", id);
            // Raw exception text stays in the log; the learner gets a short message plus a trace id for support.
            return StatusCode(502, new
            {
                code = "session_start_failed",
                message = "WAI Coach could not start your coaching session. Please try again.",
                traceId = HttpContext.TraceIdentifier,
            });
        }

        var liveReady = await _liveWorker.IsLiveMediaConfiguredAsync(cancellationToken) == true;
        try
        {
            await _voiceCallService.PrepareLiveWorkerJoinAsync(id, dropExistingJoin: liveReady, cancellationToken);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Lobby bypass failed for live join {MeetingId}.", id);
        }

        var liveAttached = false;
        LiveJoinWaitResult? joinWait = null;
        if (liveReady)
        {
            await Task.Delay(TimeSpan.FromSeconds(5), cancellationToken);
            var notified = await _liveWorker.NotifyJoinAsync(meeting.Id, cancellationToken);
            if (notified)
            {
                joinWait = await _liveWorker.WaitUntilMediaAttachedAsync(
                    meeting.Id,
                    TimeSpan.FromSeconds(50),
                    cancellationToken);
                liveAttached = joinWait.Attached;
            }
        }
        else
        {
            await _liveWorker.NotifyJoinAsync(meeting.Id, cancellationToken);
        }

        if (!liveAttached)
        {
            if (liveReady)
            {
                _logger.LogWarning(
                    "Live meeting audio did not attach for {MeetingId}. Starting a one-to-one coach call for real-time two-way voice. call={CallId} state={State} reason={Reason}",
                    id,
                    joinWait?.LastCallId ?? "(none)",
                    joinWait?.LastCallState ?? "(unknown)",
                    joinWait?.LastTerminateReason ?? "(none)");
            }
            else
            {
                _logger.LogInformation(
                    "Live media worker is not configured for {MeetingId}; starting a one-to-one coach call so the learner can talk and get replies.",
                    id);
            }

            try
            {
                // The VM worker may already be in the Teams meeting without audio. Ask it to leave
                // so the learner does not see a second coach next to the one-to-one call.
                if (liveReady)
                {
                    var left = await _liveWorker.RequestHangUpAsync(id, cancellationToken);
                    _logger.LogInformation(
                        "Asked live worker to leave meeting {MeetingId} before the one-to-one fallback (left={Left}).",
                        id,
                        left);
                }

                await _voiceCallService.CallLearnerAsync(id, cancellationToken);
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "One-to-one coach call failed during Join live {MeetingId}.", id);
                // Infrastructure details (Graph, tunnel, mailbox) are logged above, not returned to the learner.
                return StatusCode(StatusCodes.Status503ServiceUnavailable, new
                {
                    code = "live_join_unavailable",
                    message = "WAI Coach could not connect right now. Please try again in a minute.",
                    traceId = HttpContext.TraceIdentifier,
                });
            }
        }

        await _db.Entry(meeting).ReloadAsync(cancellationToken);
        meeting.Status = "InProgress";
        meeting.UpdatedAt = DateTime.UtcNow;
        await _db.SaveChangesAsync(cancellationToken);

        var updated = await LoadMeetingAsync(meeting.Id, cancellationToken);
        return Ok(ToDto(updated!));
    }

    /// <summary>
    /// Leaves the Teams meeting when a coach call is still attached to a completed meeting.
    /// Completing in the web app only changes the database, so without this the coach stays in the call.
    /// </summary>
    private async Task HangUpAttachedCallAsync(MeetingSchedule meeting, CancellationToken cancellationToken)
    {
        var callId = meeting.AcsCallConnectionId;
        if (string.IsNullOrWhiteSpace(callId))
        {
            return;
        }

        if (MeetingVoiceCallService.IsLiveWorkerJoinMarker(callId))
        {
            var left = await _liveWorker.RequestHangUpAsync(meeting.Id, cancellationToken);
            if (!left)
            {
                _logger.LogWarning(
                    "Meeting {MeetingId} is completed, but the live media worker could not be reached to leave the Teams meeting. Restart TeamsLiveMediaWorker if Teams still shows it as started.",
                    meeting.Id);
            }

            return;
        }

        try
        {
            await _calendarService.HangUpCallAsync(callId, cancellationToken);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(
                ex,
                "Could not hang up Teams call {CallId} for completed meeting {MeetingId}.",
                callId,
                meeting.Id);
        }
    }

    private async Task EnsureCoachingSessionAsync(MeetingSchedule meeting, CancellationToken cancellationToken)
    {
        if (meeting.SessionId is not null)
        {
            var existing = await _db.PracticeSessions
                .Include(s => s.Messages)
                .SingleOrDefaultAsync(s => s.Id == meeting.SessionId, cancellationToken);

            if (existing is not null)
            {
                await _practiceSessionService.EnsureOpeningMessageAsync(
                    existing,
                    meeting.Scenario,
                    cancellationToken,
                    spokenTurn: true,
                    agenda: meeting.Agenda);
            }

            meeting.Status = "InProgress";
            meeting.UpdatedAt = DateTime.UtcNow;
            return;
        }

        var session = await _practiceSessionService.CreateWithOpeningAsync(
            meeting.UserId,
            meeting.Scenario,
            cancellationToken,
            spokenTurn: true,
            agenda: meeting.Agenda);

        meeting.SessionId = session.Id;
        meeting.Status = "InProgress";
        meeting.UpdatedAt = DateTime.UtcNow;
    }

    private MeetingScheduleDto ToDto(MeetingSchedule meeting)
    {
        var dto = MeetingScheduleMapper.ToDto(meeting, _appOptions);
        dto.ScheduledEndAt = MeetingScheduleMapper.ScheduledEndUtc(meeting, _graphOptions.DefaultMeetingDurationMinutes);
        dto.TwoWayPeerCall = _voiceCallService.IsTwoWayPeerCall(meeting.AcsCallConnectionId);
        dto.JoinState = MeetingJoinState.Resolve(dto.Status, meeting.AcsCallConnectionId, dto.TwoWayPeerCall);
        return dto;
    }

    private async Task<MeetingSchedule?> LoadMeetingAsync(Guid id, CancellationToken cancellationToken)
    {
        return await _db.MeetingSchedules
            .AsNoTracking()
            .Include(x => x.Scenario)
            .Include(x => x.User)
            .Include(x => x.PracticeSession)
                .ThenInclude(s => s!.Feedback)
            .SingleOrDefaultAsync(x => x.Id == id, cancellationToken);
    }

    private static string? FirstNonEmpty(params string?[] values)
        => values.FirstOrDefault(value => !string.IsNullOrWhiteSpace(value))?.Trim();

    private static string? NormalizeAgenda(string? agenda)
    {
        if (string.IsNullOrWhiteSpace(agenda))
        {
            return null;
        }

        var trimmed = agenda.Trim();
        return trimmed.Length == 0 ? null : trimmed;
    }
}
