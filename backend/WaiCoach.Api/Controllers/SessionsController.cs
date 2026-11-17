using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using WaiCoach.Api.Data;
using WaiCoach.Api.DTOs;
using WaiCoach.Api.Entities;
using WaiCoach.Api.Services;

namespace WaiCoach.Api.Controllers;

[ApiController]
[Route("api/sessions")]
public class SessionsController : ControllerBase
{
    private readonly WaiCoachDbContext _db;
    private readonly IPracticeSessionService _practiceSessionService;
    private readonly IMeetingVoiceCallService _voiceCalls;
    private readonly IPostMeetingFeedbackNotifier _feedbackNotifier;
    private readonly IScenarioVoiceResolver _voiceResolver;
    private readonly ILogger<SessionsController> _logger;

    public SessionsController(
        WaiCoachDbContext db,
        IPracticeSessionService practiceSessionService,
        IMeetingVoiceCallService voiceCalls,
        IPostMeetingFeedbackNotifier feedbackNotifier,
        IScenarioVoiceResolver voiceResolver,
        ILogger<SessionsController> logger)
    {
        _db = db;
        _practiceSessionService = practiceSessionService;
        _voiceCalls = voiceCalls;
        _feedbackNotifier = feedbackNotifier;
        _voiceResolver = voiceResolver;
        _logger = logger;
    }

    [HttpPost]
    public async Task<ActionResult<SessionDto>> CreateSession(
        [FromBody] CreateSessionRequest request,
        CancellationToken cancellationToken)
    {
        if (!ModelState.IsValid)
        {
            return ValidationProblem(ModelState);
        }

        var scenario = await _db.Scenarios
            .FirstOrDefaultAsync(s => s.Id == request.ScenarioId, cancellationToken);

        if (scenario is null)
        {
            return NotFound(new { message = "Scenario not found." });
        }

        var userId = RequestUser.Resolve(Request, request.UserId);
        var userExists = await _db.Users.AnyAsync(u => u.Id == userId, cancellationToken);
        if (!userExists)
        {
            return BadRequest(new { message = "User not found." });
        }

        PracticeSession session;
        try
        {
            session = await _practiceSessionService.CreateWithOpeningAsync(userId, scenario, cancellationToken);
        }
        catch (ClaudeApiException ex)
        {
            _logger.LogError(ex, "Failed to generate opening customer message.");
            return StatusCode(502, new { message = "Unable to start conversation with AI customer.", detail = ex.Message });
        }

        await _db.SaveChangesAsync(cancellationToken);

        session.Scenario = scenario;
        var voice = _voiceResolver.Resolve(scenario);
        return CreatedAtAction(nameof(GetSession), new { id = session.Id }, session.ToDto(customerVoiceName: voice));
    }

    [HttpGet("{id:guid}")]
    public async Task<ActionResult<SessionDto>> GetSession(Guid id, CancellationToken cancellationToken)
    {
        var session = await _db.PracticeSessions
            .AsNoTracking()
            .Include(s => s.Scenario!)
                .ThenInclude(sc => sc.Persona)
            .Include(s => s.Messages)
            .FirstOrDefaultAsync(s => s.Id == id, cancellationToken);

        if (session is null)
        {
            return NotFound(new { message = "Session not found." });
        }

        var voice = session.Scenario is null
            ? null
            : _voiceResolver.Resolve(session.Scenario, session.Scenario.Persona);
        return Ok(session.ToDto(customerVoiceName: voice));
    }

    [HttpPost("{id:guid}/messages")]
    public async Task<ActionResult<SendMessageResponse>> SendMessage(
        Guid id,
        [FromBody] SendMessageRequest request,
        [FromQuery] bool skipTeamsSpeak = false,
        [FromQuery] bool spokenTurn = false,
        CancellationToken cancellationToken = default)
    {
        if (!ModelState.IsValid)
        {
            return ValidationProblem(ModelState);
        }

        var session = await _db.PracticeSessions
            .Include(s => s.User)
            .Include(s => s.Scenario)
            .Include(s => s.Messages)
            .FirstOrDefaultAsync(s => s.Id == id, cancellationToken);

        if (session is null)
        {
            return NotFound(new { message = "Session not found." });
        }

        if (!string.Equals(session.Status, "InProgress", StringComparison.OrdinalIgnoreCase))
        {
            return BadRequest(new { message = "Session is already completed." });
        }

        try
        {
            var meetingAgenda = await _db.MeetingSchedules
                .AsNoTracking()
                .Where(m => m.SessionId == session.Id)
                .Select(m => m.Agenda)
                .FirstOrDefaultAsync(cancellationToken);

            var (userMessage, aiMessage) = await _practiceSessionService.ReplyToUserAsync(
                session,
                request.Message,
                cancellationToken,
                spokenTurn,
                meetingAgenda);
            await _db.SaveChangesAsync(cancellationToken);

            var endsInterview = await IsInterviewFinishedAsync(session, cancellationToken);

            if (!skipTeamsSpeak && !string.IsNullOrWhiteSpace(aiMessage.Message))
            {
                try
                {
                    await _voiceCalls.SpeakForSessionAsync(id, aiMessage.Message, cancellationToken);
                }
                catch (Exception ex)
                {
                    _logger.LogWarning(ex, "Could not speak the reply into the Teams meeting for session {SessionId}", id);
                }
            }

            return Ok(new SendMessageResponse
            {
                UserMessage = userMessage.ToDto(),
                AiMessage = aiMessage.ToDto(),
                EndsInterview = endsInterview
            });
        }
        catch (ClaudeApiException ex)
        {
            _logger.LogError(ex, "Failed to generate AI reply for session {SessionId}", id);
            return StatusCode(502, new { message = "Unable to get AI customer response.", detail = ex.Message });
        }
    }

    /// <summary>
    /// Interview only: true once every scripted question is asked and the coach has said its closing line.
    /// Role-play sessions and interviews without a numbered question list always return false.
    /// </summary>
    private async Task<bool> IsInterviewFinishedAsync(PracticeSession session, CancellationToken cancellationToken)
    {
        if (!ScenarioPracticeTypes.IsInterview(session.Scenario?.PracticeType))
        {
            return false;
        }

        var questions = InterviewFlowPlanner.ParseQuestionList(session.Scenario?.SystemPrompt);
        if (questions.Count == 0)
        {
            return false;
        }

        var history = await _db.ConversationMessages
            .AsNoTracking()
            .Where(m => m.SessionId == session.Id)
            .OrderBy(m => m.CreatedAt)
            .ToListAsync(cancellationToken);

        return InterviewFlowPlanner.IsClosingDelivered(questions, history);
    }

    [HttpPost("{id:guid}/complete")]
    public async Task<ActionResult<FeedbackDto>> CompleteSession(Guid id, CancellationToken cancellationToken)
    {
        var session = await _db.PracticeSessions
            .Include(s => s.Scenario)
            .Include(s => s.Messages)
            .Include(s => s.Feedback)
            .Include(s => s.User)
            .FirstOrDefaultAsync(s => s.Id == id, cancellationToken);

        if (session is null)
        {
            return NotFound(new { message = "Session not found." });
        }

        try
        {
            var feedback = await _practiceSessionService.CompleteWithFeedbackAsync(session, cancellationToken);
            await _db.SaveChangesAsync(cancellationToken);

            var linkedMeeting = await _db.MeetingSchedules
                .AsNoTracking()
                .Include(m => m.User)
                .Include(m => m.Scenario)
                .FirstOrDefaultAsync(m => m.SessionId == session.Id, cancellationToken);

            try
            {
                if (linkedMeeting is null)
                {
                    await _feedbackNotifier.NotifyAsync(
                        PostMeetingFeedbackContext.ForSession(session.User, feedback),
                        cancellationToken);
                }
                else
                {
                    var isLiveJoin = MeetingVoiceCallService.IsLiveWorkerJoinMarker(linkedMeeting.AcsCallConnectionId);
                    _logger.LogInformation(
                        "Sending post-meeting notifications for linked meeting {MeetingId} session {SessionId} (liveJoin={LiveJoin}).",
                        linkedMeeting.Id,
                        session.Id,
                        isLiveJoin);
                    await _feedbackNotifier.NotifyAsync(
                        PostMeetingFeedbackContext.ForMeeting(linkedMeeting, feedback, isLiveJoin),
                        cancellationToken);
                }
            }
            catch (Exception ex)
            {
                _logger.LogWarning(
                    ex,
                    "Feedback was saved but post-meeting notifications failed for session {SessionId}",
                    session.Id);
            }

            return Ok(feedback);
        }
        catch (InvalidOperationException ex)
        {
            return BadRequest(new { message = ex.Message });
        }
        catch (ClaudeApiException ex)
        {
            return StatusCode(502, new { message = "Unable to generate feedback.", detail = ex.Message });
        }
    }

    [HttpGet("{id:guid}/feedback")]
    public async Task<ActionResult<FeedbackDto>> GetFeedback(Guid id, CancellationToken cancellationToken)
    {
        var feedback = await _db.Feedbacks
            .AsNoTracking()
            .FirstOrDefaultAsync(f => f.SessionId == id, cancellationToken);

        if (feedback is null)
        {
            return NotFound(new { message = "Feedback not found for this session." });
        }

        return Ok(feedback.ToDto());
    }
}
