using System.Text.Json;
using WaiCoach.Api.DTOs;
using WaiCoach.Api.Entities;

namespace WaiCoach.Api.Services;

public static class MappingExtensions
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true
    };

    public static ScenarioDto ToDto(
        this Scenario scenario,
        Persona? persona = null,
        string? customerVoiceName = null)
    {
        var goldenRules = JsonSerializer.Deserialize<List<string>>(scenario.GoldenRules, JsonOptions)
                          ?? new List<string>();

        return new ScenarioDto
        {
            Id = scenario.Id,
            Role = scenario.Role,
            Name = scenario.Name,
            Objective = scenario.Objective,
            Difficulty = scenario.Difficulty,
            PersonaName = scenario.PersonaName,
            PersonaRole = scenario.PersonaRole,
            PersonaDescription = scenario.PersonaDescription,
            PersonaGender = scenario.PersonaGender,
            VoiceName = scenario.VoiceName,
            CustomerVoiceName = customerVoiceName ?? scenario.VoiceName ?? string.Empty,
            GoldenRules = goldenRules
        };
    }

    public static MessageDto ToDto(this ConversationMessage message) => new()
    {
        Id = message.Id,
        SenderType = message.SenderType,
        Message = message.Message,
        CreatedAt = message.CreatedAt
    };

    public static SessionDto ToDto(
        this PracticeSession session,
        bool includeMessages = true,
        string? customerVoiceName = null) => new()
    {
        Id = session.Id,
        UserId = session.UserId,
        ScenarioId = session.ScenarioId,
        StartedAt = session.StartedAt,
        EndedAt = session.EndedAt,
        Status = session.Status,
        Scenario = session.Scenario?.ToDto(session.Scenario.Persona, customerVoiceName),
        Messages = includeMessages
            ? session.Messages.OrderBy(m => m.CreatedAt).Select(m => m.ToDto()).ToList()
            : new List<MessageDto>()
    };

    public static FeedbackDto ToDto(this Feedback feedback)
    {
        var strengths = JsonSerializer.Deserialize<List<string>>(feedback.Strengths, JsonOptions) ?? new();
        var improvements = JsonSerializer.Deserialize<List<string>>(feedback.Improvements, JsonOptions) ?? new();
        var goldenRules = JsonSerializer.Deserialize<List<GoldenRuleResultDto>>(feedback.GoldenRulesResult, JsonOptions)
                          ?? new();
        var questionReviews = string.IsNullOrWhiteSpace(feedback.QuestionReviewsResult)
            ? new List<QuestionReviewDto>()
            : JsonSerializer.Deserialize<List<QuestionReviewDto>>(feedback.QuestionReviewsResult, JsonOptions) ?? new();

        return new FeedbackDto
        {
            Id = feedback.Id,
            SessionId = feedback.SessionId,
            OverallScore = feedback.OverallScore,
            CustomerSentiment = feedback.CustomerSentiment,
            Strengths = strengths,
            Improvements = improvements,
            GoldenRules = goldenRules,
            QuestionReviews = questionReviews,
            CreatedAt = feedback.CreatedAt
        };
    }
}
