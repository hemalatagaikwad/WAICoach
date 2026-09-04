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
    private readonly AppOptions _appOptions;
    private readonly ILogger<MeetingSchedulesController> _logger;

    public MeetingSchedulesController(
        WaiCoachDbContext db,
        IGraphCalendarService calendarService,
        IPracticeSessionService practiceSessionService,
        IOptions<AppOptions> appOptions,
        ILogger<MeetingSchedulesController> logger)
    {
        _db = db;
        _calendarService = calendarService;
        _practiceSessionService = practiceSessionService;
        _appOptions = appOptions.Value;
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

        return Ok(meetings.Select(MapToDto).ToList());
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

        return Ok(MapToDto(meeting));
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
            Status = "Scheduled",
            CreatedAt = DateTime.UtcNow,
            JoinUrl = _appOptions.BuildMeetingJoinUrl(meetingId)
        };

        if (!string.IsNullOrEmpty(user.Email))
        {
            try
            {
                var eventDescription = $"Coaching session for scenario: {scenario.Name}";
                var appJoinUrl = _appOptions.BuildMeetingJoinUrl(meeting.Id);
                var calendar = await _calendarService.CreateCalendarEventAsync(
                    user.Email,
                    meeting.Title,
                    eventDescription,
                    meeting.ScheduledAt,
                    request.AttendeeEmail,
                    appJoinUrl,
                    cancellationToken);

                meeting.CalendarEventId = calendar.EventId;
                if (!string.IsNullOrEmpty(calendar.EventId))
                {
                    _logger.LogInformation(
                        "Created calendar event {CalendarEventId} for meeting {MeetingId}",
                        calendar.EventId,
                        meeting.Id);
                }
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Failed to create calendar event for meeting {MeetingId}", meeting.Id);
            }
        }

        _db.MeetingSchedules.Add(meeting);
        await _db.SaveChangesAsync(cancellationToken);

        var loaded = await LoadMeetingAsync(meeting.Id, cancellationToken);
        return CreatedAtAction(nameof(GetById), new { id = meeting.Id }, MapToDto(loaded!));
    }

    [HttpGet("{id:guid}")]
    public async Task<ActionResult<MeetingScheduleDto>> GetById(Guid id, CancellationToken cancellationToken)
    {
        var meeting = await LoadMeetingAsync(id, cancellationToken);
        if (meeting is null)
        {
            return NotFound(new { message = "Meeting not found." });
        }

        return Ok(MapToDto(meeting));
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
            return Ok(MapToDto(meeting));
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
        return Ok(MapToDto(updated!));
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
        return Ok(MapToDto(updated!));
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

        if (session is not null && session.Feedback is null && session.Messages.Any(m => m.SenderType == "User"))
        {
            try
            {
                await _practiceSessionService.CompleteWithFeedbackAsync(session, cancellationToken);
            }
            catch (ClaudeApiException ex)
            {
                _logger.LogError(ex, "Failed to generate feedback for meeting {MeetingId}", id);
                return StatusCode(502, new { message = "Unable to generate feedback.", detail = ex.Message });
            }
        }
        else if (session is not null && session.Feedback is null)
        {
            session.Status = "Completed";
            session.EndedAt = DateTime.UtcNow;
        }

        meeting.Status = "Completed";
        meeting.UpdatedAt = DateTime.UtcNow;
        await _db.SaveChangesAsync(cancellationToken);

        var updated = await LoadMeetingAsync(meeting.Id, cancellationToken);
        return Ok(MapToDto(updated!));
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
                await _practiceSessionService.EnsureOpeningMessageAsync(existing, meeting.Scenario, cancellationToken);
            }

            meeting.Status = "InProgress";
            meeting.UpdatedAt = DateTime.UtcNow;
            return;
        }

        var session = await _practiceSessionService.CreateWithOpeningAsync(
            meeting.UserId,
            meeting.Scenario,
            cancellationToken);

        meeting.SessionId = session.Id;
        meeting.Status = "InProgress";
        meeting.UpdatedAt = DateTime.UtcNow;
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

    private MeetingScheduleDto MapToDto(MeetingSchedule schedule)
    {
        var sessionCompleted = schedule.PracticeSession is not null
            && string.Equals(schedule.PracticeSession.Status, "Completed", StringComparison.OrdinalIgnoreCase);
        var hasFeedback = schedule.PracticeSession?.Feedback is not null;

        return new MeetingScheduleDto
        {
            Id = schedule.Id,
            Title = schedule.Title,
            ScheduledAt = schedule.ScheduledAt,
            ScenarioId = schedule.ScenarioId,
            ScenarioName = schedule.Scenario?.Name ?? string.Empty,
            UserId = schedule.UserId,
            UserName = schedule.User?.Name ?? string.Empty,
            AttendeeEmail = schedule.AttendeeEmail,
            Status = sessionCompleted ? "Completed" : schedule.Status,
            SessionId = schedule.SessionId,
            HasFeedback = hasFeedback,
            CalendarEventId = schedule.CalendarEventId,
            JoinUrl = schedule.JoinUrl,
            AppJoinUrl = _appOptions.BuildMeetingJoinUrl(schedule.Id),
            CreatedAt = schedule.CreatedAt,
            UpdatedAt = schedule.UpdatedAt,
        };
    }
}
