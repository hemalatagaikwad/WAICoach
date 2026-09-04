namespace WaiCoach.Api.Entities;

/// <summary>
/// Links a participant (User) to a scenario for L&amp;D enrollment tracking.
/// </summary>
public class Enrollment
{
    public Guid Id { get; set; }
    public Guid UserId { get; set; }
    public Guid ScenarioId { get; set; }
    public string Status { get; set; } = "Enrolled";
    public DateTime EnrolledAt { get; set; } = DateTime.UtcNow;

    public User User { get; set; } = null!;
    public Scenario Scenario { get; set; } = null!;
}
