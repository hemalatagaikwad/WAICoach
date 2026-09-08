namespace WaiCoach.TeamsLiveMediaWorker.Models;

public sealed class FeedbackSnapshot
{
    public Guid Id { get; set; }
    public Guid SessionId { get; set; }
    public int OverallScore { get; set; }
    public string CustomerSentiment { get; set; } = string.Empty;
    public List<string> Strengths { get; set; } = [];
    public List<string> Improvements { get; set; } = [];
}
