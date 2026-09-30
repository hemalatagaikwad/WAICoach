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

    Task<bool> TryPostFeedbackToMeetingChatAsync(
        string organizerUserEmail,
        string? onlineMeetingId,
        string? joinUrl,
        string messageHtml,
        CancellationToken cancellationToken = default);
}
