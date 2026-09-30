using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using WaiCoach.Api.Data;
using WaiCoach.Api.DTOs;
using WaiCoach.Api.Services;

namespace WaiCoach.Api.Controllers;

/// <summary>
/// HTTP surface for a Teams bot / Copilot agent (or Graph transcript job) to push conversation
/// into WAI Coach and run the feedback agent. This is not a Bot Framework host.
/// </summary>
[ApiController]
[Route("api/agent")]
public class AgentController : ControllerBase
{
    private readonly WaiCoachDbContext _db;
    private readonly IPracticeSessionService _practiceSessionService;
    private readonly IPostMeetingFeedbackNotifier _feedbackNotifier;
    private readonly ILogger<AgentController> _logger;

    public AgentController(
        WaiCoachDbContext db,
        IPracticeSessionService practiceSessionService,
        IPostMeetingFeedbackNotifier feedbackNotifier,
        ILogger<AgentController> logger)
    {
        _db = db;
        _practiceSessionService = practiceSessionService;
        _feedbackNotifier = feedbackNotifier;
        _logger = logger;
    }

    /// <summary>
    /// Ingest a Teams / Graph meeting transcript into the linked coaching session, then evaluate.
    /// </summary>
    [HttpPost("meetings/{id:guid}/transcript")]
    public async Task<IActionResult> IngestMeetingTranscript(
        Guid id,
        [FromBody] IngestTranscriptRequest request,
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

        WaiCoach.Api.Entities.PracticeSession practice;
        if (meeting.SessionId is null)
        {
            practice = new WaiCoach.Api.Entities.PracticeSession
            {
                Id = Guid.NewGuid(),
                UserId = meeting.UserId,
                ScenarioId = meeting.ScenarioId,
                StartedAt = DateTime.UtcNow,
                Status = "InProgress"
            };
            _db.PracticeSessions.Add(practice);
            meeting.SessionId = practice.Id;
            meeting.Status = "InProgress";
            meeting.UpdatedAt = DateTime.UtcNow;
            practice.Scenario = meeting.Scenario;
        }
        else
        {
            practice = await _db.PracticeSessions
                .Include(s => s.Scenario)
                .Include(s => s.Messages)
                .Include(s => s.Feedback)
                .SingleAsync(s => s.Id == meeting.SessionId, cancellationToken);
        }

        try
        {
            await _practiceSessionService.IngestTranscriptAsync(practice, request, cancellationToken);
        }
        catch (InvalidOperationException ex)
        {
            return BadRequest(new { message = ex.Message });
        }

        if (!request.CompleteAndEvaluate)
        {
            meeting.Status = "InProgress";
            await _db.SaveChangesAsync(cancellationToken);
            return NoContent();
        }

        try
        {
            var feedback = await _practiceSessionService.CompleteWithFeedbackAsync(practice, cancellationToken);
            meeting.Status = "Completed";
            meeting.UpdatedAt = DateTime.UtcNow;
            await _db.SaveChangesAsync(cancellationToken);

            try
            {
                await _feedbackNotifier.NotifyAsync(
                    PostMeetingFeedbackContext.ForMeeting(meeting, feedback),
                    cancellationToken);
            }
            catch (Exception ex)
            {
                _logger.LogWarning(
                    ex,
                    "Feedback was saved but post-meeting notifications failed for meeting {MeetingId}",
                    id);
            }

            return Ok(feedback);
        }
        catch (InvalidOperationException ex)
        {
            return BadRequest(new { message = ex.Message });
        }
        catch (ClaudeApiException ex)
        {
            _logger.LogError(ex, "Feedback agent failed for meeting {MeetingId}", id);
            return StatusCode(502, new { message = "Unable to generate feedback.", detail = ex.Message });
        }
    }
}
