namespace WaiCoach.TeamsLiveMediaWorker.Models;

public sealed class ConversationTurnResult
{
    public Guid SessionId { get; init; }
    public string UserText { get; init; } = string.Empty;
    public string AiText { get; init; } = string.Empty;
}
