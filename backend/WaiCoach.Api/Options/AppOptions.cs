namespace WaiCoach.Api.Options;

public class AppOptions
{
    public const string SectionName = "App";

    /// <summary>
    /// Public frontend origin used when a Teams deep link is not configured.
    /// </summary>
    public string PublicBaseUrl { get; set; } = "http://localhost:5173";

    /// <summary>Teams app id from the sideloaded local manifest (WAI Coachlocal).</summary>
    public string TeamsAppId { get; set; } = string.Empty;

    /// <summary>Bot id from the same sideloaded app (used for chat deep links).</summary>
    public string TeamsBotId { get; set; } = string.Empty;

    /// <summary>Personal tab entity id in the Teams manifest.</summary>
    public string TeamsTabEntityId { get; set; } = "voicePractice";

    /// <summary>Public HTTPS origin Teams can load (dev tunnel / ngrok).</summary>
    public string TeamsTabBaseUrl { get; set; } = string.Empty;

    public string BuildWebJoinUrl(Guid meetingId)
    {
        var baseUrl = string.IsNullOrWhiteSpace(PublicBaseUrl)
            ? "http://localhost:5173"
            : PublicBaseUrl.TrimEnd('/');
        return $"{baseUrl}/join/{meetingId}";
    }

    /// <summary>
    /// Same Teams personal-tab deep link as the website "Open in Teams" button.
    /// Opens the Teams app on the WAI Coach Chat / Voice page — not a Teams call.
    /// </summary>
    public string BuildMeetingJoinUrl(Guid meetingId)
    {
        if (string.IsNullOrWhiteSpace(TeamsAppId) || string.IsNullOrWhiteSpace(TeamsTabBaseUrl))
        {
            return BuildWebJoinUrl(meetingId);
        }

        var entityId = string.IsNullOrWhiteSpace(TeamsTabEntityId) ? "voicePractice" : TeamsTabEntityId.Trim();
        var webUrl = $"{TeamsTabBaseUrl.TrimEnd('/')}/teams/join/{meetingId}";
        var context = System.Text.Json.JsonSerializer.Serialize(new { subEntityId = meetingId.ToString() });
        var query = string.Join("&",
            $"webUrl={Uri.EscapeDataString(webUrl)}",
            $"label={Uri.EscapeDataString("Join WAI Coach")}",
            $"context={Uri.EscapeDataString(context)}");
        return $"https://teams.microsoft.com/l/entity/{TeamsAppId.Trim()}/{entityId}?{query}";
    }

    /// <summary>Forces the desktop Teams app when a calendar client opens https in a browser.</summary>
    public string BuildTeamsDesktopJoinUrl(Guid meetingId)
    {
        var httpsUrl = BuildMeetingJoinUrl(meetingId);
        const string prefix = "https://";
        if (httpsUrl.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
        {
            return "msteams://" + httpsUrl[prefix.Length..];
        }

        return httpsUrl;
    }
}
