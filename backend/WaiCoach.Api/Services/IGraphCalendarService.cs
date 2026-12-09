using WaiCoach.Api.DTOs;

namespace WaiCoach.Api.Services;

public interface IGraphCalendarService
{
    Task<CalendarEventResult> CreateCalendarEventAsync(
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
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Moves an existing Outlook/Teams calendar event. Does not create a new event or change the join URL.
    /// </summary>
    Task<CalendarTimeUpdateResult> UpdateCalendarEventTimeAsync(
        string userEmail,
        string? eventId,
        DateTime scheduledAt,
        int? durationMinutes = null,
        CancellationToken cancellationToken = default);

    Task<string> GetUserObjectIdByEmailAsync(string email, CancellationToken cancellationToken = default);

    Task<TeamsMeetingJoinInfo> GetOnlineMeetingJoinInfoAsync(
        string userEmail,
        string? onlineMeetingId,
        string? joinUrl,
        CancellationToken cancellationToken = default);

    Task TryAllowEveryoneToBypassLobbyAsync(
        string userEmail,
        string onlineMeetingId,
        CancellationToken cancellationToken = default);

    Task<string> JoinTeamsMeetingAsync(
        TeamsMeetingJoinInfo info,
        string callbackUri,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Places an outbound 1:1 Teams call from the coach bot to a learner. Unlike a meeting
    /// join, a peer-to-peer call lets service-hosted media capture the learner's audio,
    /// which is what makes two-way voice possible.
    /// </summary>
    Task<string> StartOneOnOneCallAsync(
        string targetUserObjectId,
        string callbackUri,
        CancellationToken cancellationToken = default);

    Task PlayCallPromptAsync(
        string callId,
        string mediaUri,
        string clientContext,
        CancellationToken cancellationToken = default);

    /// <summary>Unmutes the bot in a group meeting so playPrompt can be heard.</summary>
    Task TryUnmuteCallAsync(
        string callId,
        string clientContext,
        CancellationToken cancellationToken = default);

    Task<bool?> HasHumanParticipantAsync(
        string callId,
        CancellationToken cancellationToken = default);

    Task StartCallRecordingAsync(
        string callId,
        string clientContext,
        CancellationToken cancellationToken = default,
        string? playMediaUri = null);

    Task HangUpCallAsync(string callId, CancellationToken cancellationToken = default);

    Task<byte[]?> DownloadRecordingAsync(
        string location,
        string? accessToken,
        CancellationToken cancellationToken = default);

    Task SendFeedbackEmailAsync(
        string fromUserEmail,
        IEnumerable<string> recipientEmails,
        string subject,
        string htmlBody,
        CancellationToken cancellationToken = default);

    Task<GraphMeetingChatPostResult> TryPostMeetingChatMessagesAsync(
        string organizerUserEmail,
        string? onlineMeetingId,
        string? joinUrl,
        IReadOnlyList<string> htmlMessages,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Installs the WAI Coach Teams app into a meeting chat and grants RSC consent so the bot
    /// can post meeting notifications after the session ends.
    /// </summary>
    Task<bool> TryInstallBotInMeetingChatAsync(
        string teamsAppId,
        string threadId,
        CancellationToken cancellationToken = default);
}

public sealed record GraphMeetingChatPostResult(
    bool Success,
    string? ErrorMessage,
    int MessagesPosted = 0);
