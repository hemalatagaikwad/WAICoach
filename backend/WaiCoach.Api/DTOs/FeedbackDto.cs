namespace WaiCoach.Api.DTOs;

public class FeedbackDto
{
    public Guid Id { get; set; }
    public Guid SessionId { get; set; }
    public int OverallScore { get; set; }
    public string CustomerSentiment { get; set; } = string.Empty;
    public List<string> Strengths { get; set; } = new();
    public List<string> Improvements { get; set; } = new();
    public List<GoldenRuleResultDto> GoldenRules { get; set; } = new();
    /// <summary>Interview scenarios only. Empty for role play.</summary>
    public List<QuestionReviewDto> QuestionReviews { get; set; } = new();
    public DateTime CreatedAt { get; set; }
}
