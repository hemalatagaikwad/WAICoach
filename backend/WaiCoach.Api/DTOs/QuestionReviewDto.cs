namespace WaiCoach.Api.DTOs;

/// <summary>
/// One interview question and the candidate's answer, with the model's verdict.
/// Question and answer text come from the transcript, not from the model.
/// </summary>
public class QuestionReviewDto
{
    public int Index { get; set; }
    public string Question { get; set; } = string.Empty;
    public string LearnerAnswer { get; set; } = string.Empty;
    /// <summary>Correct, Partly correct, Incorrect, Unclear, or Not answered.</summary>
    public string Verdict { get; set; } = string.Empty;
    public string Reason { get; set; } = string.Empty;
    /// <summary>Key points of a strong answer. Empty when the answer was correct.</summary>
    public string BetterAnswer { get; set; } = string.Empty;
}
