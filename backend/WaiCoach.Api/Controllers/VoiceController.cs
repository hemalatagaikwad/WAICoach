using Microsoft.AspNetCore.Mvc;
using WaiCoach.Api.DTOs;
using WaiCoach.Api.Services;

namespace WaiCoach.Api.Controllers;

/// <summary>
/// Test endpoints for Azure Speech STT/TTS (Swagger/Postman).
/// Does not touch Claude/OpenRouter or the text chat flow.
/// </summary>
[ApiController]
[Route("api/voice")]
public class VoiceController : ControllerBase
{
    private readonly ISpeechService _speechService;
    private readonly ILogger<VoiceController> _logger;

    public VoiceController(ISpeechService speechService, ILogger<VoiceController> logger)
    {
        _speechService = speechService;
        _logger = logger;
    }

    /// <summary>
    /// Speech-to-Text test. Upload an audio file (prefer WAV PCM 16-bit 16 kHz mono).
    /// </summary>
    [HttpPost("speech-to-text")]
    [RequestSizeLimit(10_000_000)]
    [Consumes("multipart/form-data")]
    [ProducesResponseType(typeof(SpeechToTextResponse), StatusCodes.Status200OK)]
    public async Task<ActionResult<SpeechToTextResponse>> SpeechToText(
        IFormFile audio,
        CancellationToken cancellationToken)
    {
        if (audio is null || audio.Length == 0)
        {
            return BadRequest(new { message = "Audio file is required. Upload a WAV file in form field 'audio'." });
        }

        try
        {
            await using var stream = audio.OpenReadStream();
            using var memory = new MemoryStream();
            await stream.CopyToAsync(memory, cancellationToken);
            var bytes = memory.ToArray();

            var text = await _speechService.SpeechToTextAsync(bytes, audio.ContentType, cancellationToken);

            return Ok(new SpeechToTextResponse { Text = text });
        }
        catch (SpeechServiceException ex)
        {
            _logger.LogError(ex, "Speech-to-Text test endpoint failed.");
            return StatusCode(ex.StatusCode ?? StatusCodes.Status502BadGateway, new
            {
                message = "Speech-to-Text failed.",
                detail = ex.Message
            });
        }
    }

    /// <summary>
    /// Text-to-Speech test. Returns JSON with base64 MP3 for easy Postman inspection,
    /// or use the /raw endpoint for direct audio download.
    /// </summary>
    [HttpPost("text-to-speech")]
    [ProducesResponseType(typeof(TextToSpeechResponse), StatusCodes.Status200OK)]
    public async Task<ActionResult<TextToSpeechResponse>> TextToSpeech(
        [FromBody] TextToSpeechRequest request,
        CancellationToken cancellationToken)
    {
        if (!ModelState.IsValid)
        {
            return ValidationProblem(ModelState);
        }

        try
        {
            var audio = await _speechService.TextToSpeechAsync(
                request.Text,
                cancellationToken,
                request.VoiceName);

            return Ok(new TextToSpeechResponse
            {
                ContentType = "audio/mpeg",
                AudioBase64 = Convert.ToBase64String(audio),
                ByteLength = audio.Length
            });
        }
        catch (SpeechServiceException ex)
        {
            _logger.LogError(ex, "Text-to-Speech test endpoint failed.");
            return StatusCode(ex.StatusCode ?? StatusCodes.Status502BadGateway, new
            {
                message = "Text-to-Speech failed.",
                detail = ex.Message
            });
        }
    }

    /// <summary>
    /// Text-to-Speech raw audio (audio/mpeg) for quick playback/download in Swagger/Postman.
    /// </summary>
    [HttpPost("text-to-speech/raw")]
    [Produces("audio/mpeg")]
    public async Task<IActionResult> TextToSpeechRaw(
        [FromBody] TextToSpeechRequest request,
        CancellationToken cancellationToken)
    {
        if (!ModelState.IsValid)
        {
            return ValidationProblem(ModelState);
        }

        try
        {
            var audio = await _speechService.TextToSpeechAsync(
                request.Text,
                cancellationToken,
                request.VoiceName);
            return File(audio, "audio/mpeg", "speech.mp3");
        }
        catch (SpeechServiceException ex)
        {
            _logger.LogError(ex, "Text-to-Speech raw endpoint failed.");
            return StatusCode(ex.StatusCode ?? StatusCodes.Status502BadGateway, new
            {
                message = "Text-to-Speech failed.",
                detail = ex.Message
            });
        }
    }
}
