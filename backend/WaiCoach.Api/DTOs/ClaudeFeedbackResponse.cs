using System.Text.Json.Serialization;

namespace WaiCoach.Api.DTOs;

public class ClaudeFeedbackResponse
{
    public int OverallScore { get; set; }
    public string CustomerSentiment { get; set; } = string.Empty;
    public List<string> Strengths { get; set; } = new();
    public List<string> Improvements { get; set; } = new();
    public List<GoldenRuleResultDto> GoldenRules { get; set; } = new();

    /// <summary>Interview only. Returned by the model by question number.</summary>
    public List<QuestionJudgementResponse> QuestionJudgements { get; set; } = new();

    /// <summary>
    /// Built on the server from the transcript after the model returns. The model never sets the
    /// question or answer text.
    /// </summary>
    [JsonIgnore]
    public List<QuestionReviewDto> QuestionReviews { get; set; } = new();
}

public class QuestionJudgementResponse
{
    public int Index { get; set; }
    public string Verdict { get; set; } = string.Empty;
    public string Reason { get; set; } = string.Empty;
    public string BetterAnswer { get; set; } = string.Empty;
}
