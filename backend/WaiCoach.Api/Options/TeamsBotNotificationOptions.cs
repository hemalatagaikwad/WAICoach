namespace WaiCoach.Api.Options;

public sealed class TeamsBotNotificationOptions
{
    public const string SectionName = "TeamsBotNotification";

    /// <summary>Internal endpoint exposed by the existing Node Teams bot.</summary>
    public string Url { get; set; } = "http://localhost:3978/api/proactive-feedback";

    /// <summary>Shared secret required by the internal notification endpoint.</summary>
    public string Secret { get; set; } = string.Empty;
}
