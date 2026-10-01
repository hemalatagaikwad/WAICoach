using Microsoft.EntityFrameworkCore;
using WaiCoach.Api.Data;
using WaiCoach.Api.DTOs.Admin;
using WaiCoach.Api.Entities;

namespace WaiCoach.Api.Services;

public static class AdminQueryHelper
{
    public static IQueryable<PracticeSession> FilterSessions(
        WaiCoachDbContext db,
        string? role,
        Guid? scenarioId,
        DateTime? from,
        DateTime? to)
    {
        var query = db.PracticeSessions
            .AsNoTracking()
            .Include(s => s.User)
            .Include(s => s.Scenario)
            .Include(s => s.Feedback)
            .AsQueryable();

        if (!string.IsNullOrWhiteSpace(role))
        {
            query = query.Where(s => s.User.Role == role || s.Scenario.Role == role);
        }

        if (scenarioId.HasValue)
        {
            query = query.Where(s => s.ScenarioId == scenarioId.Value);
        }

        if (from.HasValue)
        {
            query = query.Where(s => s.StartedAt >= from.Value);
        }

        if (to.HasValue)
        {
            var end = to.Value.Date.AddDays(1);
            query = query.Where(s => s.StartedAt < end);
        }

        return query;
    }

    public static ParticipantListItemDto ToParticipantListItem(
        User user,
        IEnumerable<PracticeSession> sessions,
        IEnumerable<Enrollment> enrollments)
    {
        var sessionList = sessions.ToList();
        var completed = sessionList.Where(s => s.Status == "Completed").ToList();
        var scores = completed
            .Where(s => s.Feedback != null)
            .Select(s => s.Feedback!.OverallScore)
            .ToList();

        var enrollmentStatuses = enrollments.Select(e => e.Status).Distinct().ToList();
        var enrollmentStatus = enrollmentStatuses.Count == 0
            ? "Not enrolled"
            : enrollmentStatuses.Contains("Enrolled")
                ? "Enrolled"
                : string.Join(", ", enrollmentStatuses);

        return new ParticipantListItemDto
        {
            Id = user.Id,
            Name = user.Name,
            Email = user.Email,
            Role = user.Role,
            Team = user.Team,
            EnrollmentStatus = enrollmentStatus,
            SessionsCompleted = completed.Count,
            AverageScore = scores.Count == 0 ? null : Math.Round(scores.Average(), 1),
            LastSessionAt = sessionList.Count == 0 ? null : sessionList.Max(s => s.StartedAt),
            Status = user.Status
        };
    }

    public static AdminScenarioDto ToAdminScenarioDto(Scenario scenario)
    {
        var rules = System.Text.Json.JsonSerializer.Deserialize<List<string>>(scenario.GoldenRules)
                    ?? new List<string>();

        return new AdminScenarioDto
        {
            Id = scenario.Id,
            Role = scenario.Role,
            Name = scenario.Name,
            Objective = scenario.Objective,
            Difficulty = scenario.Difficulty,
            PersonaName = scenario.PersonaName,
            PersonaRole = scenario.PersonaRole,
            PersonaDescription = scenario.PersonaDescription,
            SystemPrompt = scenario.SystemPrompt,
            GoldenRules = rules,
            DurationMinutes = scenario.DurationMinutes,
            Status = scenario.Status,
            CommunicationStyle = scenario.CommunicationStyle,
            PersonaGender = scenario.PersonaGender,
            VoiceName = scenario.VoiceName,
            PersonaId = scenario.PersonaId,
            RubricId = scenario.RubricId,
            KnowledgeBaseId = scenario.KnowledgeBaseId
        };
    }

    public static AdminSessionListItemDto ToAdminSessionListItem(PracticeSession session)
    {
        double? duration = null;
        if (session.EndedAt.HasValue)
        {
            duration = Math.Round((session.EndedAt.Value - session.StartedAt).TotalMinutes, 1);
        }

        return new AdminSessionListItemDto
        {
            SessionId = session.Id,
            ParticipantId = session.UserId,
            ParticipantName = session.User?.Name ?? string.Empty,
            Role = session.User?.Role ?? session.Scenario?.Role ?? string.Empty,
            ScenarioId = session.ScenarioId,
            ScenarioName = session.Scenario?.Name ?? string.Empty,
            StartedAt = session.StartedAt,
            EndedAt = session.EndedAt,
            DurationMinutes = duration,
            Status = session.Status,
            OverallScore = session.Feedback?.OverallScore,
            CustomerSentiment = session.Feedback?.CustomerSentiment
        };
    }

    public static List<TrendPointDto> BuildDailyTrend(IEnumerable<PracticeSession> sessions)
    {
        return sessions
            .GroupBy(s => DateOnly.FromDateTime(s.StartedAt.ToUniversalTime()))
            .OrderBy(g => g.Key)
            .Select(g =>
            {
                var completed = g.Where(s => s.Status == "Completed").ToList();
                var scores = completed
                    .Where(s => s.Feedback != null)
                    .Select(s => (double)s.Feedback!.OverallScore)
                    .ToList();

                return new TrendPointDto
                {
                    Date = g.Key,
                    TotalSessions = g.Count(),
                    CompletedSessions = completed.Count,
                    AverageScore = scores.Count == 0 ? null : Math.Round(scores.Average(), 1)
                };
            })
            .ToList();
    }
}
