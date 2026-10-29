using WaiCoach.Api.Entities;

namespace WaiCoach.Api.Services;

public static class MeetingRescheduleRules
{
    public static string? BlockReason(MeetingSchedule meeting, DateTime scheduledAtUtc, DateTime utcNow)
    {
        if (scheduledAtUtc == default || scheduledAtUtc.Year < 2000)
        {
            return "A valid date and time is required.";
        }

        if (scheduledAtUtc <= utcNow)
        {
            return "Choose a future date and time.";
        }

        if (string.Equals(meeting.Status, "Completed", StringComparison.OrdinalIgnoreCase)
            || string.Equals(meeting.Status, "Cancelled", StringComparison.OrdinalIgnoreCase)
            || string.Equals(meeting.Status, "Canceled", StringComparison.OrdinalIgnoreCase))
        {
            return "Completed or cancelled meetings cannot be edited.";
        }

        if (!string.Equals(meeting.Status, "Scheduled", StringComparison.OrdinalIgnoreCase))
        {
            return "Only a scheduled meeting that has not started can be edited.";
        }

        if (meeting.SessionId is not null)
        {
            return "This meeting already has a coaching session, so its time cannot be changed.";
        }

        if (!string.IsNullOrWhiteSpace(meeting.AcsCallConnectionId))
        {
            return "This meeting already has a live call, so its time cannot be changed.";
        }

        return null;
    }
}
