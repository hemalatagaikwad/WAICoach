using System.Net.Http.Headers;
using System.Text.Json;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using WaiCoach.Api.Data;
using WaiCoach.Api.DTOs;
using WaiCoach.Api.Options;
using WaiCoach.Api.Services;

namespace WaiCoach.Api.Controllers;

/// <summary>
/// Development-only helper to list Azure OpenAI deployments for this resource.
/// </summary>
[ApiController]
[Route("api/diagnostics")]
public class DiagnosticsController : ControllerBase
{
    private readonly AzureOpenAIOptions _azure;
    private readonly IHttpClientFactory _httpClientFactory;
    private readonly IWebHostEnvironment _environment;

    public DiagnosticsController(
        IOptions<AzureOpenAIOptions> azure,
        IHttpClientFactory httpClientFactory,
        IWebHostEnvironment environment)
    {
        _azure = azure.Value;
        _httpClientFactory = httpClientFactory;
        _environment = environment;
    }

    [HttpGet("azure-openai-deployments")]
    public async Task<IActionResult> ListAzureOpenAIDeployments(CancellationToken cancellationToken)
    {
        if (!_environment.IsDevelopment())
        {
            return NotFound();
        }

        if (string.IsNullOrWhiteSpace(_azure.ApiKey) || string.IsNullOrWhiteSpace(_azure.Endpoint))
        {
            return BadRequest(new { message = "AzureOpenAI ApiKey/Endpoint are not configured." });
        }

        var endpoint = _azure.Endpoint.TrimEnd('/');
        var usesV1 = endpoint.EndsWith("/openai/v1", StringComparison.OrdinalIgnoreCase);
        var resourceRoot = endpoint
            .Replace("/openai/v1", string.Empty, StringComparison.OrdinalIgnoreCase)
            .TrimEnd('/');
        var apiVersion = string.IsNullOrWhiteSpace(_azure.ApiVersion) ? "2024-08-01-preview" : _azure.ApiVersion;
        var url = usesV1
            ? $"{endpoint}/models"
            : $"{resourceRoot}/openai/deployments?api-version={apiVersion}";

        var client = _httpClientFactory.CreateClient();
        using var request = new HttpRequestMessage(HttpMethod.Get, url);
        request.Headers.TryAddWithoutValidation("api-key", _azure.ApiKey);
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", _azure.ApiKey);

        using var response = await client.SendAsync(request, cancellationToken);
        var body = await response.Content.ReadAsStringAsync(cancellationToken);

        return StatusCode((int)response.StatusCode, new
        {
            configuredModel = _azure.Model,
            endpointStyle = usesV1 ? "openai/v1" : "classic-deployments",
            requestedUrl = url,
            azureStatus = (int)response.StatusCode,
            azureBody = body,
            hint = usesV1
                ? "Deploy a chat model in Azure AI Foundry, then set AzureOpenAI:Model to that deployment name."
                : "Set AzureOpenAI:Model to one of the deployment names returned below."
        });
    }

    /// <summary>
    /// Sends a test feedback email via Graph sendMail. Development only.
    /// </summary>
    [HttpPost("test-feedback-email")]
    public async Task<IActionResult> TestFeedbackEmail(
        [FromServices] IGraphCalendarService graph,
        [FromServices] IOptions<MicrosoftGraphOptions> graphOptions,
        [FromQuery] string? to,
        CancellationToken cancellationToken)
    {
        if (!_environment.IsDevelopment())
        {
            return NotFound();
        }

        var options = graphOptions.Value;
        if (!options.Enabled)
        {
            return BadRequest(new { message = "MicrosoftGraph:Enabled is false." });
        }

        var fromEmail = options.FeedbackMailFromUserEmail?.Trim();
        if (string.IsNullOrWhiteSpace(fromEmail))
        {
            return BadRequest(new { message = "Set MicrosoftGraph:FeedbackMailFromUserEmail." });
        }

        var toEmail = string.IsNullOrWhiteSpace(to) ? fromEmail : to.Trim();

        try
        {
            await graph.SendFeedbackEmailAsync(
                fromEmail,
                new[] { toEmail },
                "WAI Coach feedback email test",
                "<p>If you received this, Graph Mail.Send is configured correctly.</p>",
                cancellationToken);

            return Ok(new
            {
                sent = true,
                from = fromEmail,
                to = toEmail,
                hint = "Check inbox and spam. If this fails with 403, add Mail.Send application permission and admin consent in Azure AD."
            });
        }
        catch (Exception ex)
        {
            return StatusCode(502, new
            {
                message = "Graph sendMail failed.",
                detail = ex.Message,
                hint = "Add Mail.Send (application) permission to the app registration and grant admin consent."
            });
        }
    }

    /// <summary>
    /// Posts a test message to a scheduled Teams meeting chat. Development only.
    /// </summary>
    [HttpPost("test-feedback-meeting-chat")]
    public async Task<IActionResult> TestFeedbackMeetingChat(
        [FromServices] ITeamsMeetingChatNotifier meetingChatNotifier,
        [FromServices] IOptions<AppOptions> appOptions,
        [FromServices] WaiCoachDbContext db,
        [FromServices] IOptions<MicrosoftGraphOptions> graphOptions,
        [FromQuery] Guid meetingId,
        [FromQuery] bool liveJoin = false,
        CancellationToken cancellationToken = default)
    {
        if (!_environment.IsDevelopment())
        {
            return NotFound();
        }

        var options = graphOptions.Value;
        if (!options.PostFeedbackToMeetingChat)
        {
            return BadRequest(new { message = "MicrosoftGraph:PostFeedbackToMeetingChat is false." });
        }

        var meeting = await db.MeetingSchedules
            .AsNoTracking()
            .Include(m => m.User)
            .Include(m => m.Scenario)
            .SingleOrDefaultAsync(m => m.Id == meetingId, cancellationToken);

        if (meeting is null)
        {
            return NotFound(new { message = "Meeting not found." });
        }

        if (!TeamsMeetingUrls.IsNativeTeamsJoinUrl(meeting.JoinUrl))
        {
            return BadRequest(new
            {
                message = "Meeting has no native Teams join URL.",
                joinUrl = meeting.JoinUrl,
                hint = "Schedule a new meeting after Graph calendar integration is working."
            });
        }

        var app = appOptions.Value;
        if (meeting.SessionId is null)
        {
            return BadRequest(new { message = "Meeting has no session. Join live or start the meeting first." });
        }

        var sessionId = meeting.SessionId.Value;
        FeedbackDto feedback;
        var storedFeedback = await db.Feedbacks
            .AsNoTracking()
            .SingleOrDefaultAsync(f => f.SessionId == sessionId, cancellationToken);
        if (storedFeedback is not null)
        {
            feedback = storedFeedback.ToDto();
        }
        else
        {
            feedback = new FeedbackDto
            {
                SessionId = sessionId,
                OverallScore = 8,
                CustomerSentiment = "Positive",
                Strengths = ["Test strength"],
                Improvements = ["Test improvement"],
                GoldenRules = []
            };
        }

        var context = PostMeetingFeedbackContext.ForMeeting(meeting, feedback, liveJoin);

        try
        {
            var result = await meetingChatNotifier.SendAsync(
                context,
                app.BuildWebFeedbackUrl(sessionId),
                app.BuildFeedbackUrl(sessionId),
                cancellationToken);

            return result.Delivered
                ? Ok(new
                {
                    posted = true,
                    meetingId = meeting.Id,
                    threadId = context.ThreadId,
                    joinUrl = meeting.JoinUrl,
                    hint = "Open the scheduled Teams meeting and check the Chat tab."
                })
                : StatusCode(502, new
                {
                    posted = false,
                    meetingId = meeting.Id,
                    threadId = context.ThreadId,
                    joinUrl = meeting.JoinUrl,
                    reason = result.Reason,
                    hint = "Add delegated ChatMessage.Send to the app registration, run POST /api/diagnostics/meeting-chat-delegated-auth/device-code, then paste MicrosoftGraph:MeetingChatDelegatedRefreshToken in appsettings.Development.json."
                });
        }
        catch (Exception ex)
        {
            return StatusCode(502, new
            {
                posted = false,
                message = "Teams meeting chat feedback test failed.",
                detail = ex.Message,
                meetingId = meeting.Id,
                threadId = context.ThreadId,
                joinUrl = meeting.JoinUrl
            });
        }
    }

    /// <summary>
    /// Starts a one-time Microsoft sign-in to obtain a delegated refresh token for meeting chat. Development only.
    /// </summary>
    [HttpPost("meeting-chat-delegated-auth/device-code")]
    public async Task<IActionResult> StartMeetingChatDelegatedDeviceCode(
        [FromServices] IOptions<MicrosoftGraphOptions> graphOptions,
        CancellationToken cancellationToken)
    {
        if (!_environment.IsDevelopment())
        {
            return NotFound();
        }

        var graph = graphOptions.Value;
        if (string.IsNullOrWhiteSpace(graph.TenantId)
            || string.IsNullOrWhiteSpace(graph.ClientId)
            || string.IsNullOrWhiteSpace(graph.ClientSecret))
        {
            return BadRequest(new { message = "MicrosoftGraph TenantId, ClientId, and ClientSecret are required." });
        }

        var client = _httpClientFactory.CreateClient();
        using var request = new HttpRequestMessage(HttpMethod.Post,
            $"https://login.microsoftonline.com/{graph.TenantId}/oauth2/v2.0/devicecode")
        {
            Content = new FormUrlEncodedContent(new Dictionary<string, string>
            {
                { "client_id", graph.ClientId },
                { "scope", "https://graph.microsoft.com/ChatMessage.Send offline_access" }
            })
        };

        using var response = await client.SendAsync(request, cancellationToken);
        var body = await response.Content.ReadAsStringAsync(cancellationToken);
        if (!response.IsSuccessStatusCode)
        {
            return StatusCode(502, new { message = "Could not start device code flow.", detail = body });
        }

        using var json = JsonDocument.Parse(body);
        return Ok(new
        {
            userCode = json.RootElement.GetProperty("user_code").GetString(),
            verificationUri = json.RootElement.GetProperty("verification_uri").GetString(),
            message = json.RootElement.GetProperty("message").GetString(),
            deviceCode = json.RootElement.GetProperty("device_code").GetString(),
            expiresIn = json.RootElement.GetProperty("expires_in").GetInt32(),
            nextStep = "After signing in, call POST /api/diagnostics/meeting-chat-delegated-auth/token with { \"deviceCode\": \"...\" }."
        });
    }

    /// <summary>
    /// Exchanges a device code for a refresh token to store in MicrosoftGraph:MeetingChatDelegatedRefreshToken.
    /// </summary>
    [HttpPost("meeting-chat-delegated-auth/token")]
    public async Task<IActionResult> ExchangeMeetingChatDelegatedDeviceCode(
        [FromBody] DeviceCodeTokenRequest request,
        [FromServices] IOptions<MicrosoftGraphOptions> graphOptions,
        CancellationToken cancellationToken)
    {
        if (!_environment.IsDevelopment())
        {
            return NotFound();
        }

        if (string.IsNullOrWhiteSpace(request.DeviceCode))
        {
            return BadRequest(new { message = "deviceCode is required." });
        }

        var graph = graphOptions.Value;
        var client = _httpClientFactory.CreateClient();
        var exchange = await ExchangeDeviceCodeAsync(client, graph, request.DeviceCode.Trim(), cancellationToken);
        if (exchange.Pending)
        {
            return StatusCode(202, new
            {
                message = "Waiting for browser sign-in to finish.",
                hint = "Complete sign-in at https://login.microsoft.com/device, then call this endpoint again or use /wait-for-token."
            });
        }

        if (!exchange.Success)
        {
            return StatusCode(502, new
            {
                message = "Device code exchange failed.",
                detail = exchange.RawBody,
                friendlyMessage = exchange.FriendlyMessage
            });
        }

        return Ok(new
        {
            refreshToken = exchange.RefreshToken,
            expiresIn = exchange.ExpiresIn,
            hint = "Copy refreshToken into MicrosoftGraph:MeetingChatDelegatedRefreshToken in appsettings.Development.json, restart the API, then retry test-feedback-meeting-chat."
        });
    }

    /// <summary>
    /// Polls Microsoft until the device sign-in completes, then returns the refresh token.
    /// </summary>
    [HttpPost("meeting-chat-delegated-auth/wait-for-token")]
    public async Task<IActionResult> WaitForMeetingChatDelegatedToken(
        [FromBody] DeviceCodeTokenRequest request,
        [FromServices] IOptions<MicrosoftGraphOptions> graphOptions,
        CancellationToken cancellationToken)
    {
        if (!_environment.IsDevelopment())
        {
            return NotFound();
        }

        if (string.IsNullOrWhiteSpace(request.DeviceCode))
        {
            return BadRequest(new { message = "deviceCode is required." });
        }

        var graph = graphOptions.Value;
        var client = _httpClientFactory.CreateClient();
        var deviceCode = request.DeviceCode.Trim();
        var deadline = DateTime.UtcNow.AddMinutes(14);

        while (DateTime.UtcNow < deadline)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var exchange = await ExchangeDeviceCodeAsync(client, graph, deviceCode, cancellationToken);
            if (exchange.Pending)
            {
                await Task.Delay(TimeSpan.FromSeconds(3), cancellationToken);
                continue;
            }

            if (!exchange.Success)
            {
                return StatusCode(502, new
                {
                    message = "Device code exchange failed.",
                    detail = exchange.RawBody,
                    friendlyMessage = exchange.FriendlyMessage
                });
            }

            return Ok(new
            {
                refreshToken = exchange.RefreshToken,
                expiresIn = exchange.ExpiresIn,
                hint = "Copy refreshToken into MicrosoftGraph:MeetingChatDelegatedRefreshToken in appsettings.Development.json, restart the API, then retry test-feedback-meeting-chat."
            });
        }

        return StatusCode(504, new
        {
            message = "Timed out waiting for browser sign-in.",
            hint = "Run /device-code again, sign in within 15 minutes, then call /wait-for-token immediately."
        });
    }

    private static async Task<DeviceCodeExchangeResult> ExchangeDeviceCodeAsync(
        HttpClient client,
        MicrosoftGraphOptions graph,
        string deviceCode,
        CancellationToken cancellationToken)
    {
        using var tokenRequest = new HttpRequestMessage(HttpMethod.Post,
            $"https://login.microsoftonline.com/{graph.TenantId}/oauth2/v2.0/token")
        {
            Content = new FormUrlEncodedContent(BuildDeviceCodeTokenForm(graph, deviceCode))
        };

        using var response = await client.SendAsync(tokenRequest, cancellationToken);
        var body = await response.Content.ReadAsStringAsync(cancellationToken);
        if (response.IsSuccessStatusCode)
        {
            using var json = JsonDocument.Parse(body);
            return new DeviceCodeExchangeResult(
                Success: true,
                Pending: false,
                RefreshToken: json.RootElement.GetProperty("refresh_token").GetString(),
                ExpiresIn: json.RootElement.TryGetProperty("expires_in", out var expires)
                    ? expires.GetInt32()
                    : null,
                RawBody: body,
                FriendlyMessage: null);
        }

        var oauthError = TryReadOAuthError(body);
        if (string.Equals(oauthError, "authorization_pending", StringComparison.OrdinalIgnoreCase))
        {
            return new DeviceCodeExchangeResult(false, true, null, null, body, "Complete sign-in in the browser first.");
        }

        return new DeviceCodeExchangeResult(
            Success: false,
            Pending: false,
            RefreshToken: null,
            ExpiresIn: null,
            RawBody: body,
            FriendlyMessage: DescribeOAuthError(body));
    }

    private static Dictionary<string, string> BuildDeviceCodeTokenForm(
        MicrosoftGraphOptions graph,
        string deviceCode)
    {
        return new Dictionary<string, string>
        {
            { "grant_type", "urn:ietf:params:oauth:grant-type:device_code" },
            { "client_id", graph.ClientId },
            { "device_code", deviceCode },
            { "scope", "https://graph.microsoft.com/ChatMessage.Send offline_access" }
        };
    }

    private static string? TryReadOAuthError(string body)
    {
        try
        {
            using var json = JsonDocument.Parse(body);
            return json.RootElement.TryGetProperty("error", out var error)
                ? error.GetString()
                : null;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private static string DescribeOAuthError(string body)
    {
        try
        {
            using var json = JsonDocument.Parse(body);
            var description = json.RootElement.TryGetProperty("error_description", out var value)
                ? value.GetString()
                : body;

            if (description?.Contains("AADSTS70008", StringComparison.OrdinalIgnoreCase) == true
                || description?.Contains("expired_token", StringComparison.OrdinalIgnoreCase) == true)
            {
                return "The device code expired or was already used. Run /device-code again, sign in immediately, then call /wait-for-token once.";
            }

            if (description?.Contains("AADSTS7000014", StringComparison.OrdinalIgnoreCase) == true)
            {
                return "The deviceCode value is invalid. Use deviceCode from the latest /device-code response only.";
            }

            if (description?.Contains("AADSTS65001", StringComparison.OrdinalIgnoreCase) == true)
            {
                return "Admin consent for delegated ChatMessage.Send is missing. Ask admin to grant consent, then retry.";
            }

            return description ?? body;
        }
        catch (JsonException)
        {
            return body;
        }
    }

    public sealed class DeviceCodeTokenRequest
    {
        public string DeviceCode { get; set; } = string.Empty;
    }

    private sealed record DeviceCodeExchangeResult(
        bool Success,
        bool Pending,
        string? RefreshToken,
        int? ExpiresIn,
        string RawBody,
        string? FriendlyMessage);
}
