using Azure.Messaging;
using Microsoft.AspNetCore.Mvc;
using WaiCoach.Api.Services;

namespace WaiCoach.Api.Controllers;

[ApiController]
[Route("api/calls")]
public class CallEventsController : ControllerBase
{
    private readonly IMeetingVoiceCallService _voiceCalls;
    private readonly CallAudioCache _audioCache;
    private readonly ILogger<CallEventsController> _logger;

    public CallEventsController(
        IMeetingVoiceCallService voiceCalls,
        CallAudioCache audioCache,
        ILogger<CallEventsController> logger)
    {
        _voiceCalls = voiceCalls;
        _audioCache = audioCache;
        _logger = logger;
    }

    [HttpPost("events")]
    public async Task<IActionResult> Events(CancellationToken cancellationToken)
    {
        using var reader = new StreamReader(Request.Body);
        var json = await reader.ReadToEndAsync(cancellationToken);
        if (string.IsNullOrWhiteSpace(json))
        {
            return Ok();
        }

        IEnumerable<CloudEvent> events;
        try
        {
            events = CloudEvent.ParseMany(BinaryData.FromString(json))
                ?? Array.Empty<CloudEvent>();
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Could not parse ACS callback payload.");
            return Ok();
        }

        await _voiceCalls.HandleCallbackEventsAsync(events, cancellationToken);
        return Ok();
    }

    [HttpGet("audio/{id}")]
    public IActionResult Audio(string id)
    {
        if (!_audioCache.TryGet(id, out var bytes, out var contentType))
        {
            return NotFound();
        }

        return File(bytes, contentType);
    }
}
