using System.Net.Http.Headers;
using System.Text.Json;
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
        string? participantName = null,
        int? durationMinutes = null,
        string? participantEmail = null,
        string? agenda = null,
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

            var eventObject = BuildCalendarEvent(
                title,
                description,
                scheduledAt,
                attendeeEmail,
                appJoinUrl,
                participantName,
                durationMinutes,
                userEmail,
                participantEmail,
                agenda);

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
            result.JoinUrl = ExtractJoinUrl(root);
            result.OnlineMeetingId = ExtractOnlineMeetingId(root);

            await EnrichOnlineMeetingAsync(userEmail, result, cancellationToken);

            _logger.LogInformation(
                "Created Teams online meeting {EventId} for user {UserEmail} lasting {DurationMinutes} minutes (joinUrl present: {HasJoin})",
                result.EventId,
                userEmail,
                ResolveDurationMinutes(durationMinutes),
                !string.IsNullOrEmpty(result.JoinUrl));

            return result;
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error creating calendar event for user {UserEmail}", userEmail);
            return result;
        }
    }

    public async Task<CalendarTimeUpdateResult> UpdateCalendarEventTimeAsync(
        string userEmail,
        string? eventId,
        DateTime scheduledAt,
        int? durationMinutes = null,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(eventId))
        {
            _logger.LogWarning(
                "Meeting for {UserEmail} has no calendar event id, so only the database time can change.",
                userEmail);
            return CalendarTimeUpdateResult.NotLinked();
        }

        if (!_options.Enabled)
        {
            return CalendarTimeUpdateResult.Failed(
                "Microsoft Graph is turned off, so the Teams calendar event cannot be updated and the meeting time was not changed.");
        }

        try
        {
            var token = await GetAccessTokenAsync(cancellationToken);
            if (string.IsNullOrEmpty(token))
            {
                return CalendarTimeUpdateResult.Failed(
                    "Could not reach Microsoft Graph to update the Teams calendar event.");
            }

            var resolvedDurationMinutes = ResolveDurationMinutes(durationMinutes);
            var start = GraphCalendarClock.AsUtc(scheduledAt);
            var payload = new
            {
                start = new
                {
                    dateTime = GraphCalendarClock.FormatUtc(start),
                    timeZone = "UTC"
                },
                end = new
                {
                    dateTime = GraphCalendarClock.FormatUtc(start.AddMinutes(resolvedDurationMinutes)),
                    timeZone = "UTC"
                }
            };

            var request = new HttpRequestMessage(
                HttpMethod.Patch,
                $"https://graph.microsoft.com/v1.0/users/{Uri.EscapeDataString(userEmail)}/events/{Uri.EscapeDataString(eventId)}")
            {
                Content = new StringContent(
                    JsonSerializer.Serialize(payload),
                    System.Text.Encoding.UTF8,
                    "application/json")
            };
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);

            var response = await _httpClient.SendAsync(request, cancellationToken);
            var responseContent = await response.Content.ReadAsStringAsync(cancellationToken);
            if (!response.IsSuccessStatusCode)
            {
                _logger.LogError(
                    "Failed to update calendar event {EventId}. Status: {StatusCode}, Error: {Error}",
                    eventId,
                    response.StatusCode,
                    responseContent);
                return CalendarTimeUpdateResult.Failed(
                    "The meeting time was not changed because Microsoft Graph could not update the Teams calendar event.");
            }

            _logger.LogInformation(
                "Updated Teams calendar event {EventId} for {UserEmail} to {Start} for {DurationMinutes} minutes.",
                eventId,
                userEmail,
                GraphCalendarClock.FormatUtc(start),
                resolvedDurationMinutes);
            return CalendarTimeUpdateResult.Updated();
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error updating calendar event {EventId} for {UserEmail}", eventId, userEmail);
            return CalendarTimeUpdateResult.Failed(
                "The meeting time was not changed because the Teams calendar update failed.");
        }
    }

    public async Task<string> GetUserObjectIdByEmailAsync(
        string email,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(email))
        {
            throw new InvalidOperationException("A learner email is required to place the Teams call.");
        }

        if (!_options.Enabled)
        {
            throw new InvalidOperationException(
                "Microsoft Graph is disabled. Set MicrosoftGraph:Enabled to true in appsettings.Development.local.json and restart the API.");
        }

        var token = await GetAccessTokenAsync(cancellationToken);
        if (string.IsNullOrEmpty(token))
        {
            throw new InvalidOperationException(
                "Could not get a Graph token. Check MicrosoftGraph TenantId, ClientId, and ClientSecret.");
        }

        var trimmed = email.Trim();
        var objectId = await TryGetUserByIdOrUpnAsync(token, trimmed, cancellationToken);
        if (!string.IsNullOrWhiteSpace(objectId))
        {
            return objectId;
        }

        objectId = await TryFindUserByMailAsync(token, trimmed, cancellationToken);
        if (!string.IsNullOrWhiteSpace(objectId))
        {
            return objectId;
        }

        throw new InvalidOperationException(
            $"Graph could not find '{trimmed}' in tenant {_options.TenantId}. " +
            "Use a real Microsoft 365 email from this tenant (not example.com). " +
            "On the app registration grant Application permission User.Read.All and click Admin consent.");
    }

    private async Task<string?> TryGetUserByIdOrUpnAsync(
        string token,
        string email,
        CancellationToken cancellationToken)
    {
        var request = new HttpRequestMessage(
            HttpMethod.Get,
            $"https://graph.microsoft.com/v1.0/users/{Uri.EscapeDataString(email)}?$select=id,mail,userPrincipalName");
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);

        var response = await _httpClient.SendAsync(request, cancellationToken);
        var body = await response.Content.ReadAsStringAsync(cancellationToken);
        if (response.IsSuccessStatusCode)
        {
            using var doc = System.Text.Json.JsonDocument.Parse(body);
            return doc.RootElement.TryGetProperty("id", out var id) ? id.GetString() : null;
        }

        _logger.LogWarning(
            "Graph user GET failed for {Email}. Status={Status} Body={Body}",
            email,
            (int)response.StatusCode,
            body);

        if ((int)response.StatusCode == 403)
        {
            throw new InvalidOperationException(
                "Graph returned 403. Open Entra ID → App registrations → this Client ID → API permissions. " +
                "Add Microsoft Graph Application permission User.Read.All, then Grant admin consent.");
        }

        return null;
    }

    private async Task<string?> TryFindUserByMailAsync(
        string token,
        string email,
        CancellationToken cancellationToken)
    {
        var escaped = email.Replace("'", "''");
        var filter = Uri.EscapeDataString($"mail eq '{escaped}' or userPrincipalName eq '{escaped}'");
        var request = new HttpRequestMessage(
            HttpMethod.Get,
            $"https://graph.microsoft.com/v1.0/users?$select=id,mail,userPrincipalName&$filter={filter}");
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        request.Headers.TryAddWithoutValidation("ConsistencyLevel", "eventual");

        var response = await _httpClient.SendAsync(request, cancellationToken);
        var body = await response.Content.ReadAsStringAsync(cancellationToken);
        if (!response.IsSuccessStatusCode)
        {
            _logger.LogWarning(
                "Graph user filter failed for {Email}. Status={Status} Body={Body}",
                email,
                (int)response.StatusCode,
                body);
            return null;
        }

        using var doc = System.Text.Json.JsonDocument.Parse(body);
        if (!doc.RootElement.TryGetProperty("value", out var value) || value.GetArrayLength() == 0)
        {
            return null;
        }

        return value[0].TryGetProperty("id", out var id) ? id.GetString() : null;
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

    private static string? ExtractOnlineMeetingId(System.Text.Json.JsonElement root)
    {
        if (root.TryGetProperty("onlineMeeting", out var onlineMeeting)
            && onlineMeeting.ValueKind == System.Text.Json.JsonValueKind.Object
            && onlineMeeting.TryGetProperty("id", out var id))
        {
            return id.GetString();
        }

        return null;
    }

    private string? _meetingChatAccessToken;
    private DateTime _meetingChatTokenExpiresAt = DateTime.MinValue;

    private async Task<string?> GetMeetingChatAccessTokenAsync(CancellationToken cancellationToken)
    {
        var refreshToken = _options.MeetingChatDelegatedRefreshToken?.Trim();
        if (string.IsNullOrEmpty(refreshToken))
        {
            return null;
        }

        if (!string.IsNullOrEmpty(_meetingChatAccessToken)
            && DateTime.UtcNow < _meetingChatTokenExpiresAt.AddMinutes(-1))
        {
            return _meetingChatAccessToken;
        }

        try
        {
            // Device-code sign-in creates a public-client refresh token; do not send client_secret.
            var request = new HttpRequestMessage(HttpMethod.Post,
                $"https://login.microsoftonline.com/{_options.TenantId}/oauth2/v2.0/token")
            {
                Content = new FormUrlEncodedContent(new Dictionary<string, string>
                {
                    { "client_id", _options.ClientId },
                    { "grant_type", "refresh_token" },
                    { "refresh_token", refreshToken },
                    { "scope", "https://graph.microsoft.com/ChatMessage.Send offline_access" }
                })
            };

            var response = await _httpClient.SendAsync(request, cancellationToken);
            var content = await response.Content.ReadAsStringAsync(cancellationToken);
            if (!response.IsSuccessStatusCode)
            {
                _logger.LogError(
                    "Failed to refresh delegated meeting chat token. Status: {StatusCode}, Body: {Body}",
                    response.StatusCode,
                    content);
                return null;
            }

            using var tokenData = JsonDocument.Parse(content);
            _meetingChatAccessToken = tokenData.RootElement.GetProperty("access_token").GetString();
            var expiresIn = tokenData.RootElement.GetProperty("expires_in").GetInt32();
            _meetingChatTokenExpiresAt = DateTime.UtcNow.AddSeconds(expiresIn);
            return _meetingChatAccessToken;
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to acquire delegated meeting chat token.");
            return null;
        }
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

    private static void AddRequiredAttendee(
        List<object> attendees,
        HashSet<string> invited,
        string? email,
        string organizerEmail)
    {
        if (string.IsNullOrWhiteSpace(email))
        {
            return;
        }

        var trimmed = email.Trim();
        if (string.Equals(trimmed, organizerEmail.Trim(), StringComparison.OrdinalIgnoreCase))
        {
            return;
        }

        if (!invited.Add(trimmed))
        {
            return;
        }

        attendees.Add(new
        {
            emailAddress = new { address = trimmed },
            type = "required"
        });
    }

    /// <summary>
    /// Renders the meeting agenda as safe, HTML-encoded markup for the calendar event body so
    /// participants can see it before the meeting. Multi-line agendas become a bullet list;
    /// a single line stays a plain paragraph.
    /// </summary>
    private static string BuildAgendaHtml(string agenda)
    {
        var lines = agenda
            .Replace("\r\n", "\n", StringComparison.Ordinal)
            .Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

        if (lines.Length == 0)
        {
            return string.Empty;
        }

        if (lines.Length == 1)
        {
            return "<p><b>Agenda</b></p>" +
                   $"<p>{System.Net.WebUtility.HtmlEncode(lines[0])}</p>";
        }

        var items = string.Concat(lines.Select(
            line => $"<li>{System.Net.WebUtility.HtmlEncode(line)}</li>"));
        return $"<p><b>Agenda</b></p><ul>{items}</ul>";
    }

    private int ResolveDurationMinutes(int? durationMinutes)
    {
        var minutes = durationMinutes is > 0
            ? durationMinutes.Value
            : _options.DefaultMeetingDurationMinutes;
        return Math.Clamp(minutes, 1, 480);
    }

    private object BuildCalendarEvent(
        string title,
        string description,
        DateTime scheduledAt,
        string? attendeeEmail,
        string? appJoinUrl,
        string? participantName,
        int? durationMinutes,
        string organizerEmail,
        string? participantEmail,
        string? agenda = null)
    {
        var resolvedDurationMinutes = ResolveDurationMinutes(durationMinutes);
        var attendees = new List<object>();
        var invited = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        AddRequiredAttendee(attendees, invited, participantEmail, organizerEmail);
        AddRequiredAttendee(attendees, invited, attendeeEmail, organizerEmail);

        var participant = string.IsNullOrWhiteSpace(participantName)
            ? "The participant"
            : participantName.Trim();
        var safeParticipant = System.Net.WebUtility.HtmlEncode(participant);
        var participantIsOrganizer = string.IsNullOrWhiteSpace(participantEmail)
            || string.Equals(participantEmail.Trim(), organizerEmail.Trim(), StringComparison.OrdinalIgnoreCase);
        var roleLine = participantIsOrganizer
            ? $"{safeParticipant} joins this meeting."
            : $"{safeParticipant} is invited to this meeting as an attendee.";

        var bodyHtml = $"<p>{System.Net.WebUtility.HtmlEncode(description)}</p>";

        if (!string.IsNullOrWhiteSpace(agenda))
        {
            bodyHtml += BuildAgendaHtml(agenda);
        }

        bodyHtml +=
            "<p><b>Join the Microsoft Teams meeting</b> at the scheduled time. " +
            $"{roleLine}</p>" +
            "<p>Open the calendar Join link. If WAI Coach is waiting in the lobby, admit it.</p>";

        if (!string.IsNullOrWhiteSpace(appJoinUrl))
        {
            var safeJoinUrl = System.Net.WebUtility.HtmlEncode(appJoinUrl);
            bodyHtml +=
                $"<p>Optional practice tab (chat / microphone page): <a href=\"{safeJoinUrl}\">Open WAI Coach</a></p>";
        }

        bodyHtml += "<p>Meeting scheduled via WAI Coach</p>";

        return new
        {
            subject = title,
            bodyPreview = participantIsOrganizer
                ? $"{description} Join the Teams meeting. {participant} joins this meeting."
                : $"{description} Join the Teams meeting. {participant} is invited as an attendee.",
            body = new
            {
                contentType = "HTML",
                content = bodyHtml
            },
            location = new
            {
                displayName = "Microsoft Teams Meeting"
            },
            start = new
            {
                dateTime = GraphCalendarClock.FormatUtc(scheduledAt),
                timeZone = "UTC"
            },
            end = new
            {
                dateTime = GraphCalendarClock.FormatUtc(scheduledAt.AddMinutes(resolvedDurationMinutes)),
                timeZone = "UTC"
            },
            attendees,
            isOnlineMeeting = true,
            onlineMeetingProvider = "teamsForBusiness",
            isReminderOn = true,
            reminderMinutesBeforeStart = 15
        };
    }

    public async Task<TeamsMeetingJoinInfo> GetOnlineMeetingJoinInfoAsync(
        string userEmail,
        string? onlineMeetingId,
        string? joinUrl,
        CancellationToken cancellationToken = default)
    {
        if (TeamsMeetingUrls.TryParseJoinInfo(joinUrl, out var fromUrl) && fromUrl.CanJoinWithOrganizer)
        {
            _logger.LogInformation(
                "Using Teams join URL coordinates for {Email} (thread present: {HasThread}).",
                userEmail,
                !string.IsNullOrWhiteSpace(fromUrl.ThreadId));
            return fromUrl;
        }

        var token = await RequireTokenAsync(cancellationToken);
        string? userObjectId = null;
        try
        {
            userObjectId = await GetUserObjectIdByEmailAsync(userEmail, cancellationToken);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Could not resolve {Email} to a user object id for onlineMeetings lookup.", userEmail);
        }

        JsonElement? meeting = null;
        if (!string.IsNullOrWhiteSpace(userObjectId))
        {
            if (!string.IsNullOrWhiteSpace(onlineMeetingId))
            {
                meeting = await TryGetOnlineMeetingByIdAsync(token, userObjectId, onlineMeetingId, cancellationToken);
            }

            if (meeting is null && !string.IsNullOrWhiteSpace(joinUrl))
            {
                meeting = await TryGetOnlineMeetingByJoinUrlAsync(token, userObjectId, joinUrl, cancellationToken);
            }
        }

        if (meeting is not null)
        {
            return ParseJoinInfo(meeting.Value);
        }

        throw new InvalidOperationException(
            "Could not read Teams meeting join details from the calendar link. " +
            "Schedule a new meeting after Graph calendar is enabled, or confirm the join URL is a Teams meetup-join link.");
    }

    public async Task TryAllowEveryoneToBypassLobbyAsync(
        string userEmail,
        string onlineMeetingId,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(userEmail) || string.IsNullOrWhiteSpace(onlineMeetingId))
        {
            return;
        }

        try
        {
            var token = await RequireTokenAsync(cancellationToken);
            string userObjectId;
            try
            {
                userObjectId = await GetUserObjectIdByEmailAsync(userEmail, cancellationToken);
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Skipping lobby bypass; could not resolve {Email} to an object id.", userEmail);
                return;
            }

            var payload = JsonSerializer.Serialize(new
            {
                lobbyBypassSettings = new
                {
                    scope = "everyone",
                    isDialInBypassEnabled = true
                }
            });

            var request = new HttpRequestMessage(
                HttpMethod.Patch,
                $"https://graph.microsoft.com/v1.0/users/{userObjectId}/onlineMeetings/{Uri.EscapeDataString(onlineMeetingId)}")
            {
                Content = new StringContent(payload, System.Text.Encoding.UTF8, "application/json")
            };
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);

            var response = await _httpClient.SendAsync(request, cancellationToken);
            var body = await response.Content.ReadAsStringAsync(cancellationToken);
            if (!response.IsSuccessStatusCode)
            {
                _logger.LogWarning(
                    "Could not set lobby bypass for meeting {MeetingId}. Status={Status} Body={Body}",
                    onlineMeetingId,
                    (int)response.StatusCode,
                    body);
            }
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Lobby bypass update failed for {OnlineMeetingId}", onlineMeetingId);
        }
    }

    public async Task<string> JoinTeamsMeetingAsync(
        TeamsMeetingJoinInfo info,
        string callbackUri,
        CancellationToken cancellationToken = default)
    {
        var token = await RequireTokenAsync(cancellationToken);
        var tenantId = FirstNonEmpty(info.OrganizerTenantId, _options.TenantId);

        Exception? lastError = null;
        if (info.CanJoinWithOrganizer)
        {
            try
            {
                return await PostJoinCallAsync(
                    token,
                    BuildOrganizerJoinPayload(info, callbackUri, tenantId),
                    cancellationToken);
            }
            catch (Exception ex)
            {
                lastError = ex;
                _logger.LogWarning(ex, "Organizer/chatInfo join failed; trying meeting ID if available.");
            }
        }

        if (info.CanJoinWithMeetingId)
        {
            return await PostJoinCallAsync(
                token,
                BuildMeetingIdJoinPayload(info, callbackUri, tenantId),
                cancellationToken);
        }

        throw lastError ?? new InvalidOperationException(
            "The Teams meeting is missing chat/organizer details needed for the AI to join.");
    }

    public async Task<string> StartOneOnOneCallAsync(
        string targetUserObjectId,
        string callbackUri,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(targetUserObjectId))
        {
            throw new InvalidOperationException("A learner object id is required to place the coach call.");
        }

        var token = await RequireTokenAsync(cancellationToken);
        var payload = new Dictionary<string, object?>
        {
            ["@odata.type"] = "#microsoft.graph.call",
            ["callbackUri"] = callbackUri,
            ["direction"] = "outgoing",
            ["requestedModalities"] = new[] { "audio" },
            ["mediaConfig"] = new Dictionary<string, object?>
            {
                ["@odata.type"] = "#microsoft.graph.serviceHostedMediaConfig"
            },
            ["targets"] = new object[]
            {
                new Dictionary<string, object?>
                {
                    ["@odata.type"] = "#microsoft.graph.invitationParticipantInfo",
                    ["identity"] = new Dictionary<string, object?>
                    {
                        ["@odata.type"] = "#microsoft.graph.identitySet",
                        ["user"] = new Dictionary<string, object?>
                        {
                            ["@odata.type"] = "#microsoft.graph.identity",
                            ["id"] = targetUserObjectId
                        }
                    }
                }
            },
            ["tenantId"] = _options.TenantId
        };

        return await PostJoinCallAsync(token, payload, cancellationToken);
    }

    public async Task PlayCallPromptAsync(
        string callId,
        string mediaUri,
        string clientContext,
        CancellationToken cancellationToken = default)
    {
        var token = await RequireTokenAsync(cancellationToken);
        var payload = new Dictionary<string, object?>
        {
            ["clientContext"] = clientContext,
            ["prompts"] = new object[]
            {
                new Dictionary<string, object?>
                {
                    ["@odata.type"] = "#microsoft.graph.mediaPrompt",
                    ["mediaInfo"] = new Dictionary<string, object?>
                    {
                        ["@odata.type"] = "#microsoft.graph.mediaInfo",
                        ["uri"] = mediaUri,
                        ["resourceId"] = Guid.NewGuid().ToString("N")
                    }
                }
            }
        };

        await SendGraphAsync(
            token,
            HttpMethod.Post,
            $"https://graph.microsoft.com/v1.0/communications/calls/{Uri.EscapeDataString(callId)}/playPrompt",
            payload,
            cancellationToken);
    }

    public async Task TryUnmuteCallAsync(
        string callId,
        string clientContext,
        CancellationToken cancellationToken = default)
    {
        try
        {
            var token = await RequireTokenAsync(cancellationToken);
            var payload = new Dictionary<string, object?>
            {
                ["clientContext"] = clientContext
            };
            await SendGraphAsync(
                token,
                HttpMethod.Post,
                $"https://graph.microsoft.com/v1.0/communications/calls/{Uri.EscapeDataString(callId)}/unmute",
                payload,
                cancellationToken);
            _logger.LogInformation("Unmuted Graph call {CallId} so the coach can speak in the meeting.", callId);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Could not unmute Graph call {CallId}. Unmute WAI Coach in Teams People if it is silent.", callId);
        }
    }

    public async Task<bool?> HasHumanParticipantAsync(
        string callId,
        CancellationToken cancellationToken = default)
    {
        try
        {
            var token = await RequireTokenAsync(cancellationToken);
            using var request = new HttpRequestMessage(
                HttpMethod.Get,
                $"https://graph.microsoft.com/v1.0/communications/calls/{Uri.EscapeDataString(callId)}/participants");
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
            using var response = await _httpClient.SendAsync(request, cancellationToken);
            if (!response.IsSuccessStatusCode)
            {
                _logger.LogDebug(
                    "Could not list participants for Graph call {CallId}. Status={Status}",
                    callId,
                    (int)response.StatusCode);
                return null;
            }

            var body = await response.Content.ReadAsStringAsync(cancellationToken);
            return HasHumanParticipantInJson(body);
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !cancellationToken.IsCancellationRequested)
        {
            _logger.LogDebug(ex, "Participant check failed for Graph call {CallId}.", callId);
            return null;
        }
    }

    internal static bool HasHumanParticipantInJson(string json)
    {
        if (string.IsNullOrWhiteSpace(json))
        {
            return false;
        }

        using var doc = JsonDocument.Parse(json);
        if (!doc.RootElement.TryGetProperty("value", out var participants)
            || participants.ValueKind != JsonValueKind.Array)
        {
            return false;
        }

        foreach (var participant in participants.EnumerateArray())
        {
            if (participant.TryGetProperty("info", out var info)
                && info.ValueKind == JsonValueKind.Object
                && info.TryGetProperty("identity", out var identity)
                && identity.ValueKind == JsonValueKind.Object
                && identity.TryGetProperty("user", out var user)
                && user.ValueKind == JsonValueKind.Object)
            {
                return true;
            }
        }

        return false;
    }

    public async Task StartCallRecordingAsync(
        string callId,
        string clientContext,
        CancellationToken cancellationToken = default,
        string? playMediaUri = null)
    {
        var token = await RequireTokenAsync(cancellationToken);
        var payload = new Dictionary<string, object?>
        {
            ["clientContext"] = clientContext,
            ["bargeInAllowed"] = true,
            ["maxRecordDurationInSeconds"] = Math.Clamp(_options.MaxTurnSeconds, 1, 60),
            ["initialSilenceTimeoutInSeconds"] = Math.Clamp(_options.StartSilenceSeconds, 1, 30),
            ["maxSilenceTimeoutInSeconds"] = Math.Clamp(_options.EndSilenceSeconds, 1, 10),
            ["playBeep"] = false,
            ["stopTones"] = new[] { "#" }
        };

        if (!string.IsNullOrWhiteSpace(playMediaUri))
        {
            payload["prompts"] = new object[]
            {
                new Dictionary<string, object?>
                {
                    ["@odata.type"] = "#microsoft.graph.mediaPrompt",
                    ["mediaInfo"] = new Dictionary<string, object?>
                    {
                        ["@odata.type"] = "#microsoft.graph.mediaInfo",
                        ["uri"] = playMediaUri,
                        ["resourceId"] = Guid.NewGuid().ToString("N")
                    }
                }
            };
        }

        await SendGraphAsync(
            token,
            HttpMethod.Post,
            $"https://graph.microsoft.com/v1.0/communications/calls/{Uri.EscapeDataString(callId)}/recordResponse",
            payload,
            cancellationToken);
    }

    public async Task<byte[]?> DownloadRecordingAsync(
        string location,
        string? accessToken,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(location))
        {
            return null;
        }

        var request = new HttpRequestMessage(HttpMethod.Get, location);
        if (!string.IsNullOrWhiteSpace(accessToken))
        {
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", accessToken);
        }

        var response = await _httpClient.SendAsync(request, cancellationToken);
        if (!response.IsSuccessStatusCode)
        {
            _logger.LogWarning(
                "Recording download failed. Status={Status}",
                (int)response.StatusCode);
            return null;
        }

        return await response.Content.ReadAsByteArrayAsync(cancellationToken);
    }

    public async Task SendFeedbackEmailAsync(
        string fromUserEmail,
        IEnumerable<string> recipientEmails,
        string subject,
        string htmlBody,
        CancellationToken cancellationToken = default)
    {
        if (!_options.Enabled)
        {
            throw new InvalidOperationException("Microsoft Graph integration is not enabled.");
        }

        var recipients = recipientEmails
            .Where(e => !string.IsNullOrWhiteSpace(e))
            .Select(e => e.Trim())
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();

        if (recipients.Count == 0)
        {
            throw new InvalidOperationException("At least one recipient email is required.");
        }

        if (string.IsNullOrWhiteSpace(fromUserEmail))
        {
            throw new InvalidOperationException("FeedbackMailFromUserEmail or organizer email is required.");
        }

        var token = await RequireTokenAsync(cancellationToken);
        var payload = new Dictionary<string, object?>
        {
            ["message"] = new Dictionary<string, object?>
            {
                ["subject"] = subject,
                ["body"] = new Dictionary<string, object?>
                {
                    ["contentType"] = "HTML",
                    ["content"] = htmlBody
                },
                ["toRecipients"] = recipients.Select(email => new Dictionary<string, object?>
                {
                    ["emailAddress"] = new Dictionary<string, object?>
                    {
                        ["address"] = email
                    }
                }).ToList()
            },
            ["saveToSentItems"] = true
        };

        try
        {
            await SendGraphAsync(
                token,
                HttpMethod.Post,
                $"https://graph.microsoft.com/v1.0/users/{Uri.EscapeDataString(fromUserEmail.Trim())}/sendMail",
                payload,
                cancellationToken);
        }
        catch (Exception ex)
        {
            _logger.LogError(
                ex,
                "Graph sendMail failed from {FromEmail} to [{Recipients}]. " +
                "Confirm Mail.Send application permission is granted with admin consent.",
                fromUserEmail,
                string.Join(", ", recipients));
            throw;
        }
    }

    public async Task<GraphMeetingChatPostResult> TryPostMeetingChatMessagesAsync(
        string organizerUserEmail,
        string? onlineMeetingId,
        string? joinUrl,
        IReadOnlyList<string> htmlMessages,
        CancellationToken cancellationToken = default)
    {
        if (!_options.Enabled || string.IsNullOrWhiteSpace(organizerUserEmail))
        {
            return new GraphMeetingChatPostResult(false, "Microsoft Graph is disabled or organizer email is missing.");
        }

        if (htmlMessages.Count == 0)
        {
            return new GraphMeetingChatPostResult(false, "No meeting chat messages were provided.");
        }

        TeamsMeetingJoinInfo info;
        try
        {
            info = await GetOnlineMeetingJoinInfoAsync(
                organizerUserEmail,
                onlineMeetingId,
                joinUrl,
                cancellationToken);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(
                ex,
                "Could not resolve Teams meeting for feedback chat (onlineMeetingId={HasMeetingId}, joinUrl present={HasJoinUrl}).",
                !string.IsNullOrWhiteSpace(onlineMeetingId),
                !string.IsNullOrWhiteSpace(joinUrl));
            return new GraphMeetingChatPostResult(false, ex.Message);
        }

        if (string.IsNullOrWhiteSpace(info.ThreadId))
        {
            return new GraphMeetingChatPostResult(false, "Could not resolve the Teams meeting chat thread id.");
        }

        var token = await GetMeetingChatAccessTokenAsync(cancellationToken);
        if (string.IsNullOrEmpty(token))
        {
            return new GraphMeetingChatPostResult(
                false,
                "Meeting chat requires MicrosoftGraph:MeetingChatDelegatedRefreshToken. " +
                "Grant delegated ChatMessage.Send to the app, sign in once, and paste the refresh token in appsettings. " +
                "App-only Graph tokens cannot post to live meeting chats.");
        }

        var chatId = Uri.EscapeDataString(info.ThreadId);
        var posted = 0;
        foreach (var messageHtml in htmlMessages)
        {
            if (string.IsNullOrWhiteSpace(messageHtml))
            {
                continue;
            }

            try
            {
                await SendGraphAsync(
                    token,
                    HttpMethod.Post,
                    $"https://graph.microsoft.com/v1.0/chats/{chatId}/messages",
                    new Dictionary<string, object?>
                    {
                        ["body"] = new Dictionary<string, object?>
                        {
                            ["contentType"] = "html",
                            ["content"] = messageHtml
                        }
                    },
                    cancellationToken);
                posted++;
            }
            catch (Exception ex)
            {
                _logger.LogWarning(
                    ex,
                    "Graph could not post meeting chat message {Index}/{Total} to thread {ThreadId}.",
                    posted + 1,
                    htmlMessages.Count,
                    info.ThreadId);
                return new GraphMeetingChatPostResult(false, ex.Message, posted);
            }
        }

        return new GraphMeetingChatPostResult(true, null, posted);
    }

    public async Task<bool> TryInstallBotInMeetingChatAsync(
        string teamsAppId,
        string threadId,
        CancellationToken cancellationToken = default)
    {
        if (!_options.Enabled || string.IsNullOrWhiteSpace(teamsAppId) || string.IsNullOrWhiteSpace(threadId))
        {
            return false;
        }

        var token = await GetAccessTokenAsync(cancellationToken);
        if (string.IsNullOrEmpty(token))
        {
            return false;
        }

        var chatId = Uri.EscapeDataString(threadId);
        if (await IsBotInstalledInMeetingChatAsync(token, chatId, teamsAppId, cancellationToken))
        {
            _logger.LogInformation(
                "WAI Coach Teams app is already installed in meeting chat {ThreadId}.",
                threadId);
            return true;
        }

        try
        {
            await SendGraphAsync(
                token,
                HttpMethod.Post,
                $"https://graph.microsoft.com/v1.0/chats/{chatId}/installedApps",
                new Dictionary<string, object?>
                {
                    ["teamsApp@odata.bind"] = $"https://graph.microsoft.com/v1.0/appCatalogs/teamsApps/{teamsAppId}",
                    ["consentedPermissionSet"] = new Dictionary<string, object?>
                    {
                        ["resourceSpecificPermissions"] = new object[]
                        {
                            new Dictionary<string, object?>
                            {
                                ["permissionValue"] = "OnlineMeetingNotification.Send.Chat",
                                ["permissionType"] = "Application"
                            }
                        }
                    }
                },
                cancellationToken);

            _logger.LogInformation(
                "Installed WAI Coach Teams app in meeting chat {ThreadId} with OnlineMeetingNotification.Send.Chat consent.",
                threadId);
            return true;
        }
        catch (Exception ex)
        {
            _logger.LogWarning(
                ex,
                "Could not install WAI Coach Teams app in meeting chat {ThreadId}. The bot may already be present or TeamsAppInstallation.ReadWriteForChat.All may be missing.",
                threadId);
            return false;
        }
    }

    private async Task<bool> IsBotInstalledInMeetingChatAsync(
        string token,
        string encodedChatId,
        string teamsAppId,
        CancellationToken cancellationToken)
    {
        try
        {
            var request = new HttpRequestMessage(
                HttpMethod.Get,
                $"https://graph.microsoft.com/v1.0/chats/{encodedChatId}/installedApps?$expand=teamsApp");
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
            var response = await _httpClient.SendAsync(request, cancellationToken);
            if (!response.IsSuccessStatusCode)
            {
                return false;
            }

            var body = await response.Content.ReadAsStringAsync(cancellationToken);
            using var doc = System.Text.Json.JsonDocument.Parse(body);
            if (!doc.RootElement.TryGetProperty("value", out var value))
            {
                return false;
            }

            foreach (var item in value.EnumerateArray())
            {
                if (!item.TryGetProperty("teamsApp", out var teamsApp))
                {
                    continue;
                }

                var externalId = GetString(teamsApp, "externalId");
                var id = GetString(teamsApp, "id");
                if (string.Equals(externalId, teamsAppId, StringComparison.OrdinalIgnoreCase)
                    || string.Equals(id, teamsAppId, StringComparison.OrdinalIgnoreCase))
                {
                    return true;
                }
            }
        }
        catch (Exception ex)
        {
            _logger.LogDebug(ex, "Could not list installed apps for meeting chat.");
        }

        return false;
    }

    public async Task HangUpCallAsync(string callId, CancellationToken cancellationToken = default)
    {
        var token = await RequireTokenAsync(cancellationToken);
        var request = new HttpRequestMessage(
            HttpMethod.Delete,
            $"https://graph.microsoft.com/v1.0/communications/calls/{Uri.EscapeDataString(callId)}");
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        var response = await _httpClient.SendAsync(request, cancellationToken);
        if (!response.IsSuccessStatusCode && response.StatusCode != System.Net.HttpStatusCode.NotFound)
        {
            var body = await response.Content.ReadAsStringAsync(cancellationToken);
            _logger.LogWarning("Hang up failed for call {CallId}. Status={Status} Body={Body}", callId, (int)response.StatusCode, body);
        }
    }

    private async Task EnrichOnlineMeetingAsync(
        string userEmail,
        CalendarEventResult result,
        CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(result.JoinUrl) && string.IsNullOrWhiteSpace(result.OnlineMeetingId))
        {
            return;
        }

        try
        {
            var info = await GetOnlineMeetingJoinInfoAsync(
                userEmail,
                result.OnlineMeetingId,
                result.JoinUrl,
                cancellationToken);
            result.OnlineMeetingId ??= info.OnlineMeetingId;
            if (!string.IsNullOrWhiteSpace(info.OnlineMeetingId))
            {
                await TryAllowEveryoneToBypassLobbyAsync(userEmail, info.OnlineMeetingId, cancellationToken);
            }
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Could not enrich online meeting details after calendar create.");
        }
    }

    private async Task<JsonElement?> TryGetOnlineMeetingByIdAsync(
        string token,
        string userEmail,
        string onlineMeetingId,
        CancellationToken cancellationToken)
    {
        var request = new HttpRequestMessage(
            HttpMethod.Get,
            $"https://graph.microsoft.com/v1.0/users/{userEmail}/onlineMeetings/{Uri.EscapeDataString(onlineMeetingId)}");
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        var response = await _httpClient.SendAsync(request, cancellationToken);
        var body = await response.Content.ReadAsStringAsync(cancellationToken);
        if (!response.IsSuccessStatusCode)
        {
            _logger.LogWarning(
                "Get onlineMeeting by id failed. Status={Status} Body={Body}",
                (int)response.StatusCode,
                body);
            return null;
        }

        using var doc = JsonDocument.Parse(body);
        return doc.RootElement.Clone();
    }

    private async Task<JsonElement?> TryGetOnlineMeetingByJoinUrlAsync(
        string token,
        string userEmail,
        string joinUrl,
        CancellationToken cancellationToken)
    {
        var escaped = joinUrl.Replace("'", "''", StringComparison.Ordinal);
        var filter = Uri.EscapeDataString($"JoinWebUrl eq '{escaped}'");
        var request = new HttpRequestMessage(
            HttpMethod.Get,
            $"https://graph.microsoft.com/v1.0/users/{userEmail}/onlineMeetings?$filter={filter}");
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        var response = await _httpClient.SendAsync(request, cancellationToken);
        var body = await response.Content.ReadAsStringAsync(cancellationToken);
        if (!response.IsSuccessStatusCode)
        {
            _logger.LogWarning(
                "Get onlineMeeting by join URL failed. Status={Status} Body={Body}",
                (int)response.StatusCode,
                body);
            return null;
        }

        using var doc = JsonDocument.Parse(body);
        if (!doc.RootElement.TryGetProperty("value", out var value) || value.GetArrayLength() == 0)
        {
            return null;
        }

        return value[0].Clone();
    }

    private static TeamsMeetingJoinInfo ParseJoinInfo(JsonElement meeting)
    {
        var info = new TeamsMeetingJoinInfo
        {
            OnlineMeetingId = GetString(meeting, "id"),
            JoinUrl = GetString(meeting, "joinWebUrl")
        };

        if (meeting.TryGetProperty("chatInfo", out var chat) && chat.ValueKind == JsonValueKind.Object)
        {
            info.ThreadId = GetString(chat, "threadId");
            info.MessageId = GetString(chat, "messageId") ?? "0";
        }

        if (meeting.TryGetProperty("participants", out var participants)
            && participants.TryGetProperty("organizer", out var organizer)
            && organizer.TryGetProperty("identity", out var identity)
            && identity.TryGetProperty("user", out var user))
        {
            info.OrganizerId = GetString(user, "id");
            info.OrganizerTenantId = GetString(user, "tenantId");
        }

        if (meeting.TryGetProperty("joinMeetingIdSettings", out var joinSettings)
            && joinSettings.ValueKind == JsonValueKind.Object)
        {
            info.JoinMeetingId = GetString(joinSettings, "joinMeetingId");
            info.Passcode = GetString(joinSettings, "passcode");
        }

        return info;
    }

    private async Task<string> PostJoinCallAsync(
        string token,
        Dictionary<string, object?> payload,
        CancellationToken cancellationToken)
    {
        var responseBody = await SendGraphAsync(
            token,
            HttpMethod.Post,
            "https://graph.microsoft.com/v1.0/communications/calls",
            payload,
            cancellationToken);

        using var doc = JsonDocument.Parse(responseBody);
        var callId = GetString(doc.RootElement, "id");
        if (string.IsNullOrWhiteSpace(callId))
        {
            throw new InvalidOperationException("Graph joined the meeting but did not return a call id.");
        }

        return callId;
    }

    private Dictionary<string, object?> BuildOrganizerJoinPayload(
        TeamsMeetingJoinInfo info,
        string callbackUri,
        string tenantId)
    {
        return new Dictionary<string, object?>
        {
            ["@odata.type"] = "#microsoft.graph.call",
            ["callbackUri"] = callbackUri,
            ["requestedModalities"] = new[] { "audio" },
            ["mediaConfig"] = new Dictionary<string, object?>
            {
                ["@odata.type"] = "#microsoft.graph.serviceHostedMediaConfig"
            },
            ["chatInfo"] = new Dictionary<string, object?>
            {
                ["@odata.type"] = "#microsoft.graph.chatInfo",
                ["threadId"] = info.ThreadId,
                ["messageId"] = string.IsNullOrWhiteSpace(info.MessageId) ? "0" : info.MessageId
            },
            ["meetingInfo"] = new Dictionary<string, object?>
            {
                ["@odata.type"] = "#microsoft.graph.organizerMeetingInfo",
                ["organizer"] = new Dictionary<string, object?>
                {
                    ["@odata.type"] = "#microsoft.graph.identitySet",
                    ["user"] = new Dictionary<string, object?>
                    {
                        ["@odata.type"] = "#microsoft.graph.identity",
                        ["id"] = info.OrganizerId,
                        ["tenantId"] = tenantId
                    }
                },
                ["allowConversationWithoutHost"] = true
            },
            ["tenantId"] = tenantId
        };
    }

    private static Dictionary<string, object?> BuildMeetingIdJoinPayload(
        TeamsMeetingJoinInfo info,
        string callbackUri,
        string tenantId)
    {
        var joinId = info.JoinMeetingId!.Replace(" ", string.Empty, StringComparison.Ordinal);
        return new Dictionary<string, object?>
        {
            ["@odata.type"] = "#microsoft.graph.call",
            ["callbackUri"] = callbackUri,
            ["requestedModalities"] = new[] { "audio" },
            ["mediaConfig"] = new Dictionary<string, object?>
            {
                ["@odata.type"] = "#microsoft.graph.serviceHostedMediaConfig"
            },
            ["meetingInfo"] = new Dictionary<string, object?>
            {
                ["@odata.type"] = "#microsoft.graph.joinMeetingIdMeetingInfo",
                ["joinMeetingId"] = joinId,
                ["passcode"] = info.Passcode
            },
            ["tenantId"] = tenantId
        };
    }

    private async Task<string> SendGraphAsync(
        string token,
        HttpMethod method,
        string url,
        object payload,
        CancellationToken cancellationToken)
    {
        var json = JsonSerializer.Serialize(payload);
        var request = new HttpRequestMessage(method, url)
        {
            Content = new StringContent(json, System.Text.Encoding.UTF8, "application/json")
        };
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);

        var response = await _httpClient.SendAsync(request, cancellationToken);
        var body = await response.Content.ReadAsStringAsync(cancellationToken);
        if (response.IsSuccessStatusCode)
        {
            return body;
        }

        throw new InvalidOperationException(FormatCallingError((int)response.StatusCode, body));
    }

    private async Task<string> RequireTokenAsync(CancellationToken cancellationToken)
    {
        if (!_options.Enabled)
        {
            throw new InvalidOperationException(
                "Microsoft Graph is disabled. Set MicrosoftGraph:Enabled to true and restart the API.");
        }

        var token = await GetAccessTokenAsync(cancellationToken);
        if (string.IsNullOrEmpty(token))
        {
            throw new InvalidOperationException(
                "Could not get a Graph token. Check MicrosoftGraph TenantId, ClientId, and ClientSecret.");
        }

        return token;
    }

    private static string FormatCallingError(int status, string body)
    {
        var detail = body;
        try
        {
            using var doc = JsonDocument.Parse(body);
            if (doc.RootElement.TryGetProperty("error", out var error))
            {
                var message = GetString(error, "message");
                var code = GetString(error, "code");
                if (error.TryGetProperty("innerError", out var inner))
                {
                    message = FirstNonEmpty(GetString(inner, "message"), message);
                    code = FirstNonEmpty(GetString(inner, "code"), code);
                }

                detail = $"{code}: {message}";
            }
        }
        catch (JsonException)
        {
            // keep raw body
        }

        if (detail.Contains("7505", StringComparison.Ordinal)
            || detail.Contains("not registered", StringComparison.OrdinalIgnoreCase)
            || detail.Contains("calling bot", StringComparison.OrdinalIgnoreCase))
        {
            return "Graph rejected the meeting join because this app is not a calling bot. " +
                   "In Azure Portal open the Azure Bot that uses the same App ID as MicrosoftGraph:ClientId, " +
                   "enable Calling, and set the callback to https://<your-ngrok>/api/graph-calls/callback. " +
                   $"Details: {detail}";
        }

        if (status == 403)
        {
            return "Graph returned 403 starting the call. Confirm Application permissions " +
                   "Calls.JoinGroupCall.All, Calls.Initiate.All, Calls.AccessMedia.All, and " +
                   "OnlineMeetings.Read.All have admin consent. " +
                   $"Details: {detail}";
        }

        return $"Graph could not start the Teams call (HTTP {status}). {detail}";
    }

    private static string? GetString(JsonElement element, string name)
        => element.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String
            ? value.GetString()
            : null;

    private static string FirstNonEmpty(params string?[] values)
        => values.FirstOrDefault(v => !string.IsNullOrWhiteSpace(v))?.Trim() ?? string.Empty;
}
