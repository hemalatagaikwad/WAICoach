using Microsoft.EntityFrameworkCore;
using WaiCoach.Api.Data;
using WaiCoach.Api.DTOs;
using WaiCoach.Api.Entities;

namespace WaiCoach.Api.Services;

public class PracticeSessionService : IPracticeSessionService
{
    private readonly WaiCoachDbContext _db;
    private readonly IConversationAiService _conversationAiService;
    private readonly IFeedbackAiService _feedbackAiService;
    private readonly ILogger<PracticeSessionService> _logger;

    public PracticeSessionService(
        WaiCoachDbContext db,
        IConversationAiService conversationAiService,
        IFeedbackAiService feedbackAiService,
        ILogger<PracticeSessionService> logger)
    {
        _db = db;
        _conversationAiService = conversationAiService;
        _feedbackAiService = feedbackAiService;
        _logger = logger;
    }

    public async Task<PracticeSession> CreateWithOpeningAsync(
        Guid userId,
        Scenario scenario,
        CancellationToken cancellationToken = default,
        bool spokenTurn = false)
    {
        var session = new PracticeSession
        {
            Id = Guid.NewGuid(),
            UserId = userId,
            ScenarioId = scenario.Id,
            StartedAt = DateTime.UtcNow,
            Status = "InProgress"
        };

        _db.PracticeSessions.Add(session);
        await EnsureOpeningMessageAsync(session, scenario, cancellationToken, spokenTurn);
        return session;
    }

    public async Task EnsureOpeningMessageAsync(
        PracticeSession session,
        Scenario scenario,
        CancellationToken cancellationToken = default,
        bool spokenTurn = false)
    {
        var hasMessages = session.Messages.Count > 0
            || await _db.ConversationMessages.AnyAsync(m => m.SessionId == session.Id, cancellationToken);

        if (hasMessages)
        {
            return;
        }

        // A live opening must not wait on the model. GPT-5 can take longer than the HTTP
        // timeout, and that failure cancels the Teams join before the coach appears.
        var openingMessage = spokenTurn
            ? SpokenOpening(scenario)
            : await _conversationAiService.GenerateCustomerReplyAsync(
                scenario,
                Array.Empty<ConversationMessage>(),
                cancellationToken,
                spokenTurn);

        var aiMessage = new ConversationMessage
        {
            Id = Guid.NewGuid(),
            SessionId = session.Id,
            SenderType = "AI",
            Message = openingMessage,
            CreatedAt = DateTime.UtcNow
        };

        _db.ConversationMessages.Add(aiMessage);
        session.Messages.Add(aiMessage);
    }

    internal static string SpokenOpening(Scenario scenario)
    {
        var name = string.IsNullOrWhiteSpace(scenario.PersonaName) ? "your coach" : scenario.PersonaName.Trim();
        var role = string.IsNullOrWhiteSpace(scenario.PersonaRole) ? "interviewer" : scenario.PersonaRole.Trim();
        return $"Hi, I'm {name}, the {role}. Please start with a short introduction about yourself.";
    }

    public async Task<FeedbackDto> CompleteWithFeedbackAsync(
        PracticeSession session,
        CancellationToken cancellationToken = default)
    {
        if (session.Feedback is not null)
        {
            await MarkLinkedMeetingsCompletedAsync(session.Id, cancellationToken);
            return session.Feedback.ToDto();
        }

        var messages = await _db.ConversationMessages
            .Where(m => m.SessionId == session.Id)
            .OrderBy(m => m.CreatedAt)
            .ToListAsync(cancellationToken);

        if (!HasLearnerUtterance(messages))
        {
            throw new InvalidOperationException("Send at least one message before ending the session.");
        }

        var scenario = session.Scenario
            ?? await _db.Scenarios.SingleAsync(s => s.Id == session.ScenarioId, cancellationToken);

        ClaudeFeedbackResponse evaluation;
        try
        {
            evaluation = await _feedbackAiService.EvaluateSessionAsync(
                scenario,
                messages,
                cancellationToken);
        }
        catch (ClaudeApiException ex)
        {
            _logger.LogError(ex, "Failed to evaluate session {SessionId}", session.Id);
            throw;
        }

        var feedback = new Feedback
        {
            Id = Guid.NewGuid(),
            SessionId = session.Id,
            OverallScore = evaluation.OverallScore,
            CustomerSentiment = evaluation.CustomerSentiment,
            Strengths = System.Text.Json.JsonSerializer.Serialize(evaluation.Strengths),
            Improvements = System.Text.Json.JsonSerializer.Serialize(evaluation.Improvements),
            GoldenRulesResult = System.Text.Json.JsonSerializer.Serialize(evaluation.GoldenRules),
            CreatedAt = DateTime.UtcNow
        };

        session.Status = "Completed";
        session.EndedAt = DateTime.UtcNow;
        _db.Feedbacks.Add(feedback);
        session.Feedback = feedback;
        await MarkLinkedMeetingsCompletedAsync(session.Id, cancellationToken);

        return feedback.ToDto();
    }

    private async Task MarkLinkedMeetingsCompletedAsync(
        Guid sessionId,
        CancellationToken cancellationToken)
    {
        var meetings = await _db.MeetingSchedules
            .Where(meeting => meeting.SessionId == sessionId && meeting.Status != "Completed")
            .ToListAsync(cancellationToken);

        foreach (var meeting in meetings)
        {
            meeting.Status = "Completed";
            meeting.UpdatedAt = DateTime.UtcNow;
        }
    }

    public async Task<(ConversationMessage UserMessage, ConversationMessage AiMessage)> ReplyToUserAsync(
        PracticeSession session,
        string userText,
        CancellationToken cancellationToken = default,
        bool spokenTurn = false)
    {
        var trimmed = userText.Trim();
        if (string.IsNullOrWhiteSpace(trimmed))
        {
            throw new InvalidOperationException("Spoken text is empty.");
        }

        var userMessage = new ConversationMessage
        {
            Id = Guid.NewGuid(),
            SessionId = session.Id,
            SenderType = "User",
            Message = trimmed,
            CreatedAt = DateTime.UtcNow
        };

        _db.ConversationMessages.Add(userMessage);
        session.Messages.Add(userMessage);

        var scenario = session.Scenario
            ?? await _db.Scenarios.SingleAsync(s => s.Id == session.ScenarioId, cancellationToken);

        var aiReply = await _conversationAiService.GenerateCustomerReplyAsync(
            scenario,
            session.Messages.OrderBy(m => m.CreatedAt).ToList(),
            cancellationToken,
            spokenTurn);

        var aiMessage = new ConversationMessage
        {
            Id = Guid.NewGuid(),
            SessionId = session.Id,
            SenderType = "AI",
            Message = aiReply,
            CreatedAt = DateTime.UtcNow
        };

        _db.ConversationMessages.Add(aiMessage);
        session.Messages.Add(aiMessage);
        return (userMessage, aiMessage);
    }

    public async Task IngestTranscriptAsync(
        PracticeSession session,
        IngestTranscriptRequest request,
        CancellationToken cancellationToken = default)
    {
        var lines = NormalizeLines(request);
        if (lines.Count == 0)
        {
            throw new InvalidOperationException("Transcript text or lines are required.");
        }

        var now = DateTime.UtcNow;
        var offset = 0;
        foreach (var line in lines)
        {
            var sender = IsUserSpeaker(line.Speaker) ? "User" : "AI";
            var message = new ConversationMessage
            {
                Id = Guid.NewGuid(),
                SessionId = session.Id,
                SenderType = sender,
                Message = line.Text.Trim(),
                CreatedAt = now.AddSeconds(offset)
            };
            _db.ConversationMessages.Add(message);
            session.Messages.Add(message);
            offset++;
        }
    }

    private static List<TranscriptLineDto> NormalizeLines(IngestTranscriptRequest request)
    {
        if (request.Lines is { Count: > 0 })
        {
            return request.Lines
                .Where(l => !string.IsNullOrWhiteSpace(l.Text))
                .ToList();
        }

        if (string.IsNullOrWhiteSpace(request.Transcript))
        {
            return [];
        }

        return request.Transcript
            .Split(['\n', '\r'], StringSplitOptions.RemoveEmptyEntries)
            .Select(line =>
            {
                var trimmed = line.Trim();
                var colon = trimmed.IndexOf(':');
                if (colon > 0 && colon < 40)
                {
                    return new TranscriptLineDto
                    {
                        Speaker = trimmed[..colon].Trim(),
                        Text = trimmed[(colon + 1)..].Trim()
                    };
                }

                return new TranscriptLineDto { Speaker = "User", Text = trimmed };
            })
            .Where(l => !string.IsNullOrWhiteSpace(l.Text))
            .ToList();
    }

    private static bool IsUserSpeaker(string speaker)
    {
        if (string.IsNullOrWhiteSpace(speaker))
        {
            return true;
        }

        var value = speaker.Trim();
        if (value.Equals("User", StringComparison.OrdinalIgnoreCase)
            || value.Equals("Employee", StringComparison.OrdinalIgnoreCase)
            || value.Equals("Learner", StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        if (value.Equals("AI", StringComparison.OrdinalIgnoreCase)
            || value.Equals("Customer", StringComparison.OrdinalIgnoreCase)
            || value.Equals("Assistant", StringComparison.OrdinalIgnoreCase)
            || value.Equals("Bot", StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        return true;
    }

    public static bool HasLearnerUtterance(IEnumerable<ConversationMessage> messages)
        => messages.Any(m => string.Equals(m.SenderType, "User", StringComparison.OrdinalIgnoreCase));
}
