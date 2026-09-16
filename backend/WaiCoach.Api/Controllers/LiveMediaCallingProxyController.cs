using System.Text;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Options;
using WaiCoach.Api.Options;
using WaiCoach.Api.Services;

namespace WaiCoach.Api.Controllers;

/// <summary>
/// Graph cannot reach the VM on HTTPS 443. It already reaches this API through ngrok,
/// so calling notifications are forwarded to TeamsLiveMediaWorker on port 5290.
/// After a live call ends, this API also generates feedback the same way Call learner does.
/// </summary>
[ApiController]
[Route("api/live-media")]
public sealed class LiveMediaCallingProxyController : ControllerBase
{
    private readonly IHttpClientFactory _httpFactory;
    private readonly IMeetingVoiceCallService _voiceCalls;
    private readonly LiveMediaWorkerOptions _options;
    private readonly ILogger<LiveMediaCallingProxyController> _logger;

    public LiveMediaCallingProxyController(
        IHttpClientFactory httpFactory,
        IMeetingVoiceCallService voiceCalls,
        IOptions<LiveMediaWorkerOptions> options,
        ILogger<LiveMediaCallingProxyController> logger)
    {
        _httpFactory = httpFactory;
        _voiceCalls = voiceCalls;
        _options = options.Value;
        _logger = logger;
    }

    [HttpGet("calling")]
    [HttpPost("calling")]
    [HttpGet("calling/{**rest}")]
    [HttpPost("calling/{**rest}")]
    public async Task<IActionResult> ProxyCalling(string? rest, CancellationToken cancellationToken)
    {
        var origin = _options.NotifyCandidates()
            .FirstOrDefault(url => url.StartsWith("http://", StringComparison.OrdinalIgnoreCase))
            ?? _options.NotifyCandidates().FirstOrDefault();
        if (string.IsNullOrWhiteSpace(origin))
        {
            _logger.LogWarning("LiveMediaWorker:NotifyUrl is empty; cannot proxy Graph calling notifications.");
            return StatusCode(StatusCodes.Status503ServiceUnavailable);
        }

        var suffix = string.IsNullOrWhiteSpace(rest) ? string.Empty : "/" + rest.TrimStart('/');
        var target = $"{origin}/api/calling{suffix}{Request.QueryString}";
        using var request = new HttpRequestMessage(new HttpMethod(Request.Method), target);

        string? json = null;
        if (!HttpMethods.IsGet(Request.Method) && !HttpMethods.IsHead(Request.Method))
        {
            using var body = new MemoryStream();
            await Request.Body.CopyToAsync(body, cancellationToken);
            var bytes = body.ToArray();
            json = Encoding.UTF8.GetString(bytes);
            request.Content = new ByteArrayContent(bytes);
            if (!string.IsNullOrWhiteSpace(Request.ContentType))
            {
                request.Content.Headers.TryAddWithoutValidation("Content-Type", Request.ContentType);
            }
        }

        foreach (var header in Request.Headers)
        {
            if (header.Key.Equals("Host", StringComparison.OrdinalIgnoreCase)
                || header.Key.Equals("Content-Type", StringComparison.OrdinalIgnoreCase)
                || header.Key.Equals("Content-Length", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            if (!request.Headers.TryAddWithoutValidation(header.Key, header.Value.AsEnumerable())
                && request.Content is not null)
            {
                request.Content.Headers.TryAddWithoutValidation(header.Key, header.Value.AsEnumerable());
            }
        }

        try
        {
            var client = _httpFactory.CreateClient("LiveMediaWorkerProxy");
            using var response = await client.SendAsync(
                request,
                HttpCompletionOption.ResponseHeadersRead,
                cancellationToken);
            Response.StatusCode = (int)response.StatusCode;
            foreach (var header in response.Headers)
            {
                if (IsHopByHop(header.Key))
                {
                    continue;
                }

                Response.Headers[header.Key] = header.Value.ToArray();
            }

            if (response.Content is not null)
            {
                foreach (var header in response.Content.Headers)
                {
                    if (IsHopByHop(header.Key))
                    {
                        continue;
                    }

                    Response.Headers[header.Key] = header.Value.ToArray();
                }

                await response.Content.CopyToAsync(Response.Body, cancellationToken);
            }

            _logger.LogInformation(
                "Proxied Graph calling {Method} to {Target} → {Status}",
                Request.Method,
                target,
                (int)response.StatusCode);

            if (response.IsSuccessStatusCode)
            {
                var payload = json;
                _ = Task.Run(async () =>
                {
                    try
                    {
                        // Worker decrypts Graph's calling payload and updates LastCallState
                        // before we decide whether to POST complete / generate feedback.
                        await Task.Delay(TimeSpan.FromSeconds(1), CancellationToken.None);
                        await _voiceCalls.TryCompleteLiveJoinsFromCallingAsync(payload, CancellationToken.None);
                    }
                    catch (Exception ex)
                    {
                        _logger.LogError(ex, "Live join feedback after Graph calling notification failed.");
                    }
                }, CancellationToken.None);
            }

            return new EmptyResult();
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException)
        {
            _logger.LogWarning(ex, "Could not proxy Graph calling notification to {Target}.", target);
            return StatusCode(StatusCodes.Status502BadGateway);
        }
    }

    private static bool IsHopByHop(string name)
        => name.Equals("Transfer-Encoding", StringComparison.OrdinalIgnoreCase)
            || name.Equals("Connection", StringComparison.OrdinalIgnoreCase)
            || name.Equals("Keep-Alive", StringComparison.OrdinalIgnoreCase);
}
