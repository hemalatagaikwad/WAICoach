namespace WaiCoach.Api.Entities;

public class PracticeSession
{
    public Guid Id { get; set; }
    public Guid UserId { get; set; }
    public Guid ScenarioId { get; set; }
    public DateTime StartedAt { get; set; }
    public DateTime? EndedAt { get; set; }
    public string Status { get; set; } = "InProgress";

    public User User { get; set; } = null!;
    public Scenario Scenario { get; set; } = null!;
    public ICollection<ConversationMessage> Messages { get; set; } = new List<ConversationMessage>();
    public Feedback? Feedback { get; set; }
}
