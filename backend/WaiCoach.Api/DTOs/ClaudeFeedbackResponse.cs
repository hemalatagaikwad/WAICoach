namespace WaiCoach.Api.DTOs;

public class ClaudeFeedbackResponse
{
    public int OverallScore { get; set; }
    public string CustomerSentiment { get; set; } = string.Empty;
    public List<string> Strengths { get; set; } = new();
    public List<string> Improvements { get; set; } = new();
    public List<GoldenRuleResultDto> GoldenRules { get; set; } = new();
}
