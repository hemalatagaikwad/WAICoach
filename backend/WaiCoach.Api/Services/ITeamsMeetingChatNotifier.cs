using WaiCoach.Api.DTOs;

namespace WaiCoach.Api.Services;

public interface ITeamsMeetingChatNotifier
{
    Task<TeamsMeetingChatDeliveryResult> SendAsync(
        PostMeetingFeedbackContext context,
        string webFeedbackUrl,
        string teamsFeedbackUrl,
        CancellationToken cancellationToken = default);
}

public sealed record TeamsMeetingChatDeliveryResult(bool Delivered, string? Reason);
