using WaiCoach.Api.Entities;
using WaiCoach.Api.Services;

namespace WaiCoach.Api.DTOs;

public class PostMeetingFeedbackContext
{
    public required FeedbackDto Feedback { get; init; }
    public Guid? MeetingId { get; init; }
    public string? LearnerName { get; init; }
    public string? MeetingTitle { get; init; }
    public string? ScenarioName { get; init; }
    public string? OrganizerUserEmail { get; init; }
    public string? OnlineMeetingId { get; init; }
    public string? JoinUrl { get; init; }
    public string? ThreadId { get; init; }
    public string? TenantId { get; init; }
    public string? OrganizerId { get; init; }
    public string? MessageId { get; init; }
    public IReadOnlyList<string> RecipientEmails { get; init; } = Array.Empty<string>();

    /// <summary>
    /// Kept for callers that know the session ended on a live in-meeting join.
    /// The meeting chat post includes the saved transcript whenever messages exist.
    /// </summary>
    public bool PostTranscriptToMeetingChat { get; init; }

    public static PostMeetingFeedbackContext ForMeeting(
        MeetingSchedule meeting,
        FeedbackDto feedback,
        bool postTranscriptToMeetingChat = false)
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

        string? threadId = null;
        string? tenantId = null;
        string? organizerId = null;
        string? messageId = null;
        if (TeamsMeetingUrls.TryParseJoinInfo(meeting.JoinUrl, out var joinInfo))
        {
            threadId = joinInfo.ThreadId;
            tenantId = joinInfo.OrganizerTenantId;
            organizerId = joinInfo.OrganizerId;
            messageId = joinInfo.MessageId;
        }

        return new PostMeetingFeedbackContext
        {
            Feedback = feedback,
            MeetingId = meeting.Id,
            LearnerName = meeting.User?.Name,
            MeetingTitle = meeting.Title,
            ScenarioName = meeting.Scenario?.Name,
            OrganizerUserEmail = meeting.CalendarOwnerEmail(),
            OnlineMeetingId = meeting.OnlineMeetingId,
            JoinUrl = meeting.JoinUrl,
            ThreadId = threadId,
            TenantId = tenantId,
            OrganizerId = organizerId,
            MessageId = messageId,
            RecipientEmails = emails.ToList(),
            PostTranscriptToMeetingChat = postTranscriptToMeetingChat,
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
