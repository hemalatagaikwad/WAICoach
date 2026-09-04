namespace WaiCoach.Api.Entities;

public class User
{
    public Guid Id { get; set; }
    public string Name { get; set; } = string.Empty;
    public string Email { get; set; } = string.Empty;
    public string Role { get; set; } = string.Empty;
    /// <summary>Team / org unit for admin participant filters.</summary>
    public string Team { get; set; } = string.Empty;
    /// <summary>Active or Inactive for admin participant status.</summary>
    public string Status { get; set; } = "Active";

    public ICollection<PracticeSession> PracticeSessions { get; set; } = new List<PracticeSession>();
    public ICollection<Enrollment> Enrollments { get; set; } = new List<Enrollment>();
}
