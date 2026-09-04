using System.Net.Http.Headers;
using Microsoft.Extensions.Options;
using WaiCoach.Api.DTOs;
using WaiCoach.Api.Options;

namespace WaiCoach.Api.Services;

public class GraphCalendarService : IGraphCalendarService
{
    private readonly HttpClient _httpClient;
    private readonly MicrosoftGraphOptions _options;
    private readonly ILogger<GraphCalendarService> _logger;
    private string? _accessToken;
    private DateTime _tokenExpiresAt = DateTime.MinValue;

    public GraphCalendarService(
        HttpClient httpClient,
        IOptions<MicrosoftGraphOptions> options,
        ILogger<GraphCalendarService> logger)
    {
        _httpClient = httpClient;
        _options = options.Value;
        _logger = logger;
    }

    public async Task<CalendarEventResult> CreateCalendarEventAsync(
        string userEmail,
        string title,
        string description,
        DateTime scheduledAt,
        string? attendeeEmail = null,
        string? appJoinUrl = null,
        CancellationToken cancellationToken = default)
    {
        var result = new CalendarEventResult();

        if (!_options.Enabled)
        {
            _logger.LogWarning("Microsoft Graph integration is not enabled. Skipping calendar event creation.");
            return result;
        }

        try
        {
            var token = await GetAccessTokenAsync(cancellationToken);
            if (string.IsNullOrEmpty(token))
            {
                _logger.LogError("Failed to acquire access token for Microsoft Graph");
                return result;
            }

            var eventObject = BuildCalendarEvent(title, description, scheduledAt, attendeeEmail, appJoinUrl);

            var content = new StringContent(
                System.Text.Json.JsonSerializer.Serialize(eventObject),
                System.Text.Encoding.UTF8,
                "application/json");

            var request = new HttpRequestMessage(
                HttpMethod.Post,
                $"https://graph.microsoft.com/v1.0/users/{userEmail}/events")
            {
                Content = content
            };
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);

            var response = await _httpClient.SendAsync(request, cancellationToken);
            var responseContent = await response.Content.ReadAsStringAsync(cancellationToken);

            if (!response.IsSuccessStatusCode)
            {
                _logger.LogError(
                    "Failed to create calendar event. Status: {StatusCode}, Error: {Error}",
                    response.StatusCode,
                    responseContent);
                return result;
            }

            using var eventData = System.Text.Json.JsonDocument.Parse(responseContent);
            var root = eventData.RootElement;
            result.EventId = root.TryGetProperty("id", out var idEl) ? idEl.GetString() : null;
            result.JoinUrl = appJoinUrl ?? ExtractJoinUrl(root);

            _logger.LogInformation(
                "Created Teams calendar event {EventId} for user {UserEmail} (joinUrl present: {HasJoin})",
                result.EventId,
                userEmail,
                !string.IsNullOrEmpty(result.JoinUrl));

            return result;
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error creating calendar event for user {UserEmail}", userEmail);
            return result;
        }
    }

    private static string? ExtractJoinUrl(System.Text.Json.JsonElement root)
    {
        if (root.TryGetProperty("onlineMeeting", out var onlineMeeting)
            && onlineMeeting.ValueKind == System.Text.Json.JsonValueKind.Object
            && onlineMeeting.TryGetProperty("joinUrl", out var joinUrl))
        {
            return joinUrl.GetString();
        }

        if (root.TryGetProperty("onlineMeetingUrl", out var onlineMeetingUrl))
        {
            return onlineMeetingUrl.GetString();
        }

        return null;
    }

    private async Task<string?> GetAccessTokenAsync(CancellationToken cancellationToken)
    {
        if (!string.IsNullOrEmpty(_accessToken) && DateTime.UtcNow < _tokenExpiresAt.AddMinutes(-1))
        {
            return _accessToken;
        }

        try
        {
            var request = new HttpRequestMessage(HttpMethod.Post,
                $"https://login.microsoftonline.com/{_options.TenantId}/oauth2/v2.0/token")
            {
                Content = new FormUrlEncodedContent(new Dictionary<string, string>
                {
                    { "client_id", _options.ClientId },
                    { "client_secret", _options.ClientSecret },
                    { "scope", "https://graph.microsoft.com/.default" },
                    { "grant_type", "client_credentials" }
                })
            };

            var response = await _httpClient.SendAsync(request, cancellationToken);

            if (!response.IsSuccessStatusCode)
            {
                _logger.LogError("Failed to acquire token. Status: {StatusCode}", response.StatusCode);
                return null;
            }

            var content = await response.Content.ReadAsStringAsync(cancellationToken);
            var tokenData = System.Text.Json.JsonDocument.Parse(content);

            _accessToken = tokenData.RootElement.GetProperty("access_token").GetString();
            var expiresIn = tokenData.RootElement.GetProperty("expires_in").GetInt32();
            _tokenExpiresAt = DateTime.UtcNow.AddSeconds(expiresIn);

            return _accessToken;
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error acquiring access token from Microsoft Graph");
            return null;
        }
    }

    private static object BuildCalendarEvent(
        string title,
        string description,
        DateTime scheduledAt,
        string? attendeeEmail,
        string? appJoinUrl)
    {
        var attendees = new List<object>();
        if (!string.IsNullOrEmpty(attendeeEmail))
        {
            attendees.Add(new
            {
                emailAddress = new { address = attendeeEmail },
                type = "required"
            });
        }

        var bodyHtml = $"<p>{System.Net.WebUtility.HtmlEncode(description)}</p>";
        if (!string.IsNullOrWhiteSpace(appJoinUrl))
        {
            var safeJoinUrl = System.Net.WebUtility.HtmlEncode(appJoinUrl);
            var desktopUrl = appJoinUrl.StartsWith("https://", StringComparison.OrdinalIgnoreCase)
                ? "msteams://" + appJoinUrl["https://".Length..]
                : appJoinUrl;
            var safeDesktopUrl = System.Net.WebUtility.HtmlEncode(desktopUrl);
            bodyHtml +=
                "<p><b>Open WAI Coach in Teams</b> (same as the website button). Then choose Chat or Voice. This is not a Teams call.</p>" +
                $"<p><a href=\"{safeJoinUrl}\">Open in Teams</a></p>" +
                $"<p><a href=\"{safeDesktopUrl}\">Open Teams desktop app</a></p>";
        }

        bodyHtml += "<p>Meeting scheduled via WAI Coach</p>";

        return new
        {
            subject = title,
            bodyPreview = string.IsNullOrWhiteSpace(appJoinUrl)
                ? description
                : $"{description} Join WAI Coach (chat or voice): {appJoinUrl}",
            body = new
            {
                contentType = "HTML",
                content = bodyHtml
            },
            location = new
            {
                displayName = string.IsNullOrWhiteSpace(appJoinUrl)
                    ? "WAI Coach — choose Chat or Voice"
                    : appJoinUrl,
                locationUri = appJoinUrl ?? string.Empty
            },
            start = new
            {
                dateTime = scheduledAt.ToString("o"),
                timeZone = "UTC"
            },
            end = new
            {
                dateTime = scheduledAt.AddHours(1).ToString("o"),
                timeZone = "UTC"
            },
            attendees,
            isOnlineMeeting = false,
            isReminderOn = true,
            reminderMinutesBeforeStart = 15
        };
    }
}
