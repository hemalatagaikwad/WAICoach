namespace WaiCoach.Api.Options;

public sealed class TeamsBotNotificationOptions
{
    public const string SectionName = "TeamsBotNotification";

    /// <summary>Internal endpoint exposed by the existing Node Teams bot.</summary>
    public string Url { get; set; } = "http://localhost:3978/api/proactive-feedback";

    /// <summary>
    /// Optional override for posting feedback into the scheduled Teams meeting chat.
    /// Defaults to <see cref="Url"/> with the meeting-chat path.
    /// </summary>
    public string MeetingChatUrl { get; set; } = string.Empty;

    /// <summary>Shared secret required by the internal notification endpoint.</summary>
    public string Secret { get; set; } = string.Empty;
}
