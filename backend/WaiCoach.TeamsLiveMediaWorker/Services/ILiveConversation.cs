using WaiCoach.TeamsLiveMediaWorker.Models;

namespace WaiCoach.TeamsLiveMediaWorker.Services;

public interface ILiveConversation
{
    Guid SessionId { get; }

    string? CustomerVoiceName { get; }

    Task<ConversationTurnResult?> ReplyToTranscriptAsync(
        string transcript,
        CancellationToken cancellationToken = default);
}
