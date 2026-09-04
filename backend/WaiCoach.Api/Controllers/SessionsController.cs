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
    private readonly IConversationAiService _conversationAiService;
    private readonly ILogger<SessionsController> _logger;

    public SessionsController(
        WaiCoachDbContext db,
        IPracticeSessionService practiceSessionService,
        IConversationAiService conversationAiService,
        ILogger<SessionsController> logger)
    {
        _db = db;
        _practiceSessionService = practiceSessionService;
        _conversationAiService = conversationAiService;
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
        return CreatedAtAction(nameof(GetSession), new { id = session.Id }, session.ToDto());
    }

    [HttpGet("{id:guid}")]
    public async Task<ActionResult<SessionDto>> GetSession(Guid id, CancellationToken cancellationToken)
    {
        var session = await _db.PracticeSessions
            .AsNoTracking()
            .Include(s => s.Scenario)
            .Include(s => s.Messages)
            .FirstOrDefaultAsync(s => s.Id == id, cancellationToken);

        if (session is null)
        {
            return NotFound(new { message = "Session not found." });
        }

        return Ok(session.ToDto());
    }

    [HttpPost("{id:guid}/messages")]
    public async Task<ActionResult<SendMessageResponse>> SendMessage(
        Guid id,
        [FromBody] SendMessageRequest request,
        CancellationToken cancellationToken)
    {
        if (!ModelState.IsValid)
        {
            return ValidationProblem(ModelState);
        }

        var session = await _db.PracticeSessions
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

        var userMessage = new ConversationMessage
        {
            Id = Guid.NewGuid(),
            SessionId = session.Id,
            SenderType = "User",
            Message = request.Message.Trim(),
            CreatedAt = DateTime.UtcNow
        };

        _db.ConversationMessages.Add(userMessage);
        session.Messages.Add(userMessage);

        string aiReply;
        try
        {
            aiReply = await _conversationAiService.GenerateCustomerReplyAsync(
                session.Scenario,
                session.Messages.OrderBy(m => m.CreatedAt).ToList(),
                cancellationToken);
        }
        catch (ClaudeApiException ex)
        {
            _logger.LogError(ex, "Failed to generate AI reply for session {SessionId}", id);
            return StatusCode(502, new { message = "Unable to get AI customer response.", detail = ex.Message });
        }

        var aiMessage = new ConversationMessage
        {
            Id = Guid.NewGuid(),
            SessionId = session.Id,
            SenderType = "AI",
            Message = aiReply,
            CreatedAt = DateTime.UtcNow
        };

        _db.ConversationMessages.Add(aiMessage);
        await _db.SaveChangesAsync(cancellationToken);

        return Ok(new SendMessageResponse
        {
            UserMessage = userMessage.ToDto(),
            AiMessage = aiMessage.ToDto()
        });
    }

    [HttpPost("{id:guid}/complete")]
    public async Task<ActionResult<FeedbackDto>> CompleteSession(Guid id, CancellationToken cancellationToken)
    {
        var session = await _db.PracticeSessions
            .Include(s => s.Scenario)
            .Include(s => s.Messages)
            .Include(s => s.Feedback)
            .FirstOrDefaultAsync(s => s.Id == id, cancellationToken);

        if (session is null)
        {
            return NotFound(new { message = "Session not found." });
        }

        try
        {
            var feedback = await _practiceSessionService.CompleteWithFeedbackAsync(session, cancellationToken);
            await _db.SaveChangesAsync(cancellationToken);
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
