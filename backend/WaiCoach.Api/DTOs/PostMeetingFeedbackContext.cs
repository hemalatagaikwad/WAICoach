using WaiCoach.Api.Entities;

namespace WaiCoach.Api.DTOs;

public class PostMeetingFeedbackContext
{
    public required FeedbackDto Feedback { get; init; }
    public string? LearnerName { get; init; }
    public string? MeetingTitle { get; init; }
    public string? ScenarioName { get; init; }
    public string? OrganizerUserEmail { get; init; }
    public string? OnlineMeetingId { get; init; }
    public string? JoinUrl { get; init; }
    public IReadOnlyList<string> RecipientEmails { get; init; } = Array.Empty<string>();

    public static PostMeetingFeedbackContext ForMeeting(MeetingSchedule meeting, FeedbackDto feedback)
    {
        var emails = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        if (!string.IsNullOrWhiteSpace(meeting.User?.Email))
        {
            emails.Add(meeting.User.Email.Trim());
        }

        if (!string.IsNullOrWhiteSpace(meeting.AttendeeEmail))
        {
            emails.Add(meeting.AttendeeEmail.Trim());
        }

        return new PostMeetingFeedbackContext
        {
            Feedback = feedback,
            LearnerName = meeting.User?.Name,
            MeetingTitle = meeting.Title,
            ScenarioName = meeting.Scenario?.Name,
            OrganizerUserEmail = meeting.User?.Email,
            OnlineMeetingId = meeting.OnlineMeetingId,
            JoinUrl = meeting.JoinUrl,
            RecipientEmails = emails.ToList()
        };
    }

    public static PostMeetingFeedbackContext ForSession(User? user, FeedbackDto feedback)
    {
        var emails = new List<string>();
        if (!string.IsNullOrWhiteSpace(user?.Email))
        {
            emails.Add(user.Email.Trim());
        }

        return new PostMeetingFeedbackContext
        {
            Feedback = feedback,
            LearnerName = user?.Name,
            OrganizerUserEmail = user?.Email,
            RecipientEmails = emails
        };
    }
}
