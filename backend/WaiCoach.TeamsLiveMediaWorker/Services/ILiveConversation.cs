using WaiCoach.TeamsLiveMediaWorker.Models;

namespace WaiCoach.TeamsLiveMediaWorker.Services;

public interface ILiveConversation
{
    Guid SessionId { get; }

    string? CustomerVoiceName { get; }

    /// <summary>True only for an interview scenario. Role-play meetings stay on the existing turn timing.</summary>
    bool IsInterview => false;

    Task<ConversationTurnResult?> ReplyToTranscriptAsync(
        string transcript,
        CancellationToken cancellationToken = default);
}
