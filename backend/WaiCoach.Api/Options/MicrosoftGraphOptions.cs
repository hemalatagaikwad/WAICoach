namespace WaiCoach.Api.Options;

public class MicrosoftGraphOptions
{
    public const string SectionName = "MicrosoftGraph";

    public string TenantId { get; set; } = string.Empty;
    public string ClientId { get; set; } = string.Empty;
    public string ClientSecret { get; set; } = string.Empty;
    public bool Enabled { get; set; } = false;

    /// <summary>
    /// Public HTTPS origin Graph can reach for calling notifications
    /// (ngrok / App Service). Falls back to AzureCommunication:CallbackBaseUrl.
    /// </summary>
    public string CallbackBaseUrl { get; set; } = string.Empty;

    /// <summary>
    /// Graph recordResponse only captures audio on peer-to-peer service-hosted calls,
    /// so meeting joins stay one-way (the coach speaks) unless app-hosted media is added.
    /// </summary>
    public bool EnableMeetingAudioCapture { get; set; } = false;

    /// <summary>
    /// How long one spoken turn may last. Graph stops recording earlier when it detects
    /// silence, but on a noisy line it records until this limit, so keep it short enough
    /// that the coach still feels responsive.
    /// </summary>
    public int MaxTurnSeconds { get; set; } = 8;

    /// <summary>Silence before Graph gives up waiting for the learner to start talking.</summary>
    public int StartSilenceSeconds { get; set; } = 2;

    /// <summary>Silence that ends a turn once the learner has started talking.</summary>
    public int EndSilenceSeconds { get; set; } = 1;

    /// <summary>
    /// Fallback length of scheduled Teams calendar meetings, in minutes,
    /// used only when the scenario has no duration.
    /// </summary>
    public int DefaultMeetingDurationMinutes { get; set; } = 15;

    /// <summary>
    /// On a 1:1 learner call, the coach asks after the scheduled end whether to continue. Role-play only.
    /// </summary>
    public bool MeetingCheckInEnabled { get; set; } = true;

    /// <summary>Minutes added each time the learner says yes, and the wait before the next question.</summary>
    public int MeetingCheckInExtensionMinutes { get; set; } = 5;

    /// <summary>Maximum number of "yes" answers before the coach ends the call.</summary>
    public int MeetingCheckInMaxExtensions { get; set; } = 3;

    /// <summary>How long the coach waits for a yes or no before ending the call.</summary>
    public int MeetingCheckInAnswerTimeoutSeconds { get; set; } = 45;

    /// <summary>Send post-meeting feedback summary email via Graph sendMail.</summary>
    public bool SendFeedbackEmail { get; set; } = true;

    /// <summary>Post a feedback link into the Teams meeting chat after the session ends.</summary>
    public bool PostFeedbackToMeetingChat { get; set; } = true;

    /// <summary>
    /// Delegated refresh token for posting to meeting chat via Graph ChatMessage.Send.
    /// Required because Microsoft does not allow app-only chat messages in live meeting chats.
    /// </summary>
    public string MeetingChatDelegatedRefreshToken { get; set; } = string.Empty;

    /// <summary>
    /// Licensed Microsoft 365 mailbox that owns scheduled Teams meetings.
    /// The participant is invited as an attendee. When empty, the participant mailbox is the organizer.
    /// </summary>
    public string MeetingOrganizerUserEmail { get; set; } = string.Empty;

    /// <summary>
    /// Mailbox Graph sends feedback email from. Falls back to the meeting learner email when empty.
    /// Requires Mail.Send application permission.
    /// </summary>
    public string FeedbackMailFromUserEmail { get; set; } = string.Empty;
}
