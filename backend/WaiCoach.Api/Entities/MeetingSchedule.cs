namespace WaiCoach.Api.Entities;

public class MeetingSchedule
{
    public Guid Id { get; set; }
    public string Title { get; set; } = string.Empty;
    public DateTime ScheduledAt { get; set; }
    public Guid ScenarioId { get; set; }
    public Guid UserId { get; set; }
    public string? AttendeeEmail { get; set; }
    /// <summary>
    /// Optional meeting agenda set by the admin. Shown to participants in the calendar invitation
    /// and used to guide the AI coach's questions/topic order. Null on older meetings, which fall
    /// back to scenario-only behavior.
    /// </summary>
    public string? Agenda { get; set; }
    public string Status { get; set; } = "Scheduled";
    public Guid? SessionId { get; set; }
    public string? CalendarEventId { get; set; }
    /// <summary>
    /// Mailbox that owns the Teams calendar event. Empty on older meetings, which were created on the participant mailbox.
    /// </summary>
    public string? OrganizerEmail { get; set; }
    public string? JoinUrl { get; set; }
    public string? OnlineMeetingId { get; set; }
    public string? AcsCallConnectionId { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    public DateTime? UpdatedAt { get; set; }

    public Scenario Scenario { get; set; } = null!;
    public User User { get; set; } = null!;
    public PracticeSession? PracticeSession { get; set; }

    /// <summary>
    /// Mailbox Graph must use to read or update this meeting. New meetings use the configured organizer;
    /// older meetings stay on the participant mailbox where the event was created.
    /// </summary>
    public string? CalendarOwnerEmail()
    {
        if (!string.IsNullOrWhiteSpace(OrganizerEmail))
        {
            return OrganizerEmail.Trim();
        }

        return string.IsNullOrWhiteSpace(User?.Email) ? null : User.Email.Trim();
    }
}
