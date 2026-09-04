using WaiCoach.Api.DTOs;
using WaiCoach.Api.Entities;

namespace WaiCoach.Api.Services;

public interface IFeedbackAiService
{
    Task<ClaudeFeedbackResponse> EvaluateSessionAsync(
        Scenario scenario,
        IReadOnlyList<ConversationMessage> transcript,
        CancellationToken cancellationToken = default);
}
