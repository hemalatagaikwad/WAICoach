namespace WaiCoach.Api.Entities;

public class MeetingSchedule
{
    public Guid Id { get; set; }
    public string Title { get; set; } = string.Empty;
    public DateTime ScheduledAt { get; set; }
    public Guid ScenarioId { get; set; }
    public Guid UserId { get; set; }
    public string? AttendeeEmail { get; set; }
    public string Status { get; set; } = "Scheduled";
    public Guid? SessionId { get; set; }
    public string? CalendarEventId { get; set; }
    public string? JoinUrl { get; set; }
    public string? OnlineMeetingId { get; set; }
    public string? AcsCallConnectionId { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    public DateTime? UpdatedAt { get; set; }

    public Scenario Scenario { get; set; } = null!;
    public User User { get; set; } = null!;
    public PracticeSession? PracticeSession { get; set; }
}
