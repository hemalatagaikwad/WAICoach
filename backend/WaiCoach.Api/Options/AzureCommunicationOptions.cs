namespace WaiCoach.Api.Options;

public class AzureCommunicationOptions
{
    public const string SectionName = "AzureCommunication";

    public string ConnectionString { get; set; } = string.Empty;

    /// <summary>
    /// Optional Azure AI / Cognitive Services endpoint for Call Automation TextSource TTS.
    /// Media streaming still uses the existing Azure Speech resource when this is empty.
    /// </summary>
    public string CognitiveServicesEndpoint { get; set; } = string.Empty;

    /// <summary>
    /// Public HTTPS origin ACS can reach for call events and audio playback
    /// (dev tunnel / ngrok / App Service), e.g. https://api.example.com
    /// </summary>
    public string CallbackBaseUrl { get; set; } = string.Empty;

    public string CallerDisplayName { get; set; } = "WAI Coach";

    /// <summary>Start joining the calendar Teams meeting this many minutes before ScheduledAt.</summary>
    public int JoinLeadMinutes { get; set; } = 15;

    /// <summary>Keep trying to join the calendar meeting this many minutes after ScheduledAt.</summary>
    public int JoinWindowMinutes { get; set; } = 90;

    /// <summary>
    /// When true, WAI Coach joins the scheduled Teams meeting around ScheduledAt so calendar Join
    /// shows the coach in the roster. Prefers the VM live-media worker; otherwise Add AI (speak-only).
    /// Default false: the coach should join only when someone clicks Join live or opens the join link.
    /// </summary>
    public bool AutoJoinCalendarMeetings { get; set; } = false;

    public bool Enabled => !string.IsNullOrWhiteSpace(ConnectionString);
}
