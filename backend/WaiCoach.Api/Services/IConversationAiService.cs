using WaiCoach.Api.Entities;

namespace WaiCoach.Api.Services;

public interface IConversationAiService
{
    Task<string> GenerateCustomerReplyAsync(
        Scenario scenario,
        IReadOnlyList<ConversationMessage> history,
        CancellationToken cancellationToken = default,
        bool spokenTurn = false,
        string? agenda = null);
}
