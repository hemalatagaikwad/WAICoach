using WaiCoach.Api.DTOs;

namespace WaiCoach.Api.Services;

public interface IPostMeetingFeedbackNotifier
{
    Task NotifyAsync(
        PostMeetingFeedbackContext context,
        CancellationToken cancellationToken = default);
}
