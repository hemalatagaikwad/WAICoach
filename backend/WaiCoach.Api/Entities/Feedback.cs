namespace WaiCoach.Api.Entities;

public class Feedback
{
    public Guid Id { get; set; }
    public Guid SessionId { get; set; }
    public int OverallScore { get; set; }
    public string CustomerSentiment { get; set; } = string.Empty;
    public string Strengths { get; set; } = string.Empty;
    public string Improvements { get; set; } = string.Empty;
    public string GoldenRulesResult { get; set; } = string.Empty;
    public DateTime CreatedAt { get; set; }

    public PracticeSession Session { get; set; } = null!;
}
