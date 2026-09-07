using Microsoft.AspNetCore.Mvc;
using WaiCoach.Api.Services;

namespace WaiCoach.Api.Controllers;

[ApiController]
[Route("api/graph-calls")]
public class GraphCallEventsController : ControllerBase
{
    private readonly IMeetingVoiceCallService _voiceCalls;
    private readonly ILogger<GraphCallEventsController> _logger;

    public GraphCallEventsController(
        IMeetingVoiceCallService voiceCalls,
        ILogger<GraphCallEventsController> logger)
    {
        _voiceCalls = voiceCalls;
        _logger = logger;
    }

    [HttpPost("callback")]
    public async Task<IActionResult> Callback(
        [FromQuery] Guid? meetingId,
        CancellationToken cancellationToken)
    {
        using var reader = new StreamReader(Request.Body);
        var json = await reader.ReadToEndAsync(cancellationToken);
        if (string.IsNullOrWhiteSpace(json))
        {
            return Accepted();
        }

        _logger.LogInformation(
            "Graph calling notification for meeting {MeetingId} ({Length} chars)",
            meetingId,
            json.Length);

        // A single turn takes far longer than Graph waits for this webhook: recording the
        // learner, transcribing it, asking the AI, then speaking back. Acknowledge now and
        // keep working off the request's cancellation token, otherwise Graph disconnects and
        // every follow-up Graph call is cancelled mid-turn.
        _ = Task.Run(async () =>
        {
            try
            {
                await _voiceCalls.HandleGraphNotificationsAsync(json, meetingId, CancellationToken.None);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Graph calling notification failed for meeting {MeetingId}", meetingId);
            }
        }, CancellationToken.None);

        return Accepted();
    }
}
