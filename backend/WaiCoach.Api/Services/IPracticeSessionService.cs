using WaiCoach.Api.DTOs;
using WaiCoach.Api.Entities;

namespace WaiCoach.Api.Services;

public interface IPracticeSessionService
{
    Task<PracticeSession> CreateWithOpeningAsync(
        Guid userId,
        Scenario scenario,
        CancellationToken cancellationToken = default,
        bool spokenTurn = false,
        string? agenda = null);

    Task EnsureOpeningMessageAsync(
        PracticeSession session,
        Scenario scenario,
        CancellationToken cancellationToken = default,
        bool spokenTurn = false,
        string? agenda = null);

    Task<FeedbackDto> CompleteWithFeedbackAsync(
        PracticeSession session,
        CancellationToken cancellationToken = default);

    Task IngestTranscriptAsync(
        PracticeSession session,
        IngestTranscriptRequest request,
        CancellationToken cancellationToken = default);

    Task<(ConversationMessage UserMessage, ConversationMessage AiMessage)> ReplyToUserAsync(
        PracticeSession session,
        string userText,
        CancellationToken cancellationToken = default,
        bool spokenTurn = false,
        string? agenda = null);
}
