namespace WaiCoach.TeamsLiveMediaWorker.Models;

public sealed class ConversationTurnResult
{
    public Guid SessionId { get; init; }
    public string UserText { get; init; } = string.Empty;
    public string AiText { get; init; } = string.Empty;

    /// <summary>Interview only: the coach has closed the interview, so the call ends after the reply is spoken.</summary>
    public bool EndsInterview { get; init; }
}
