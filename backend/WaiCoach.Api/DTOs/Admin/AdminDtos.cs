using System.ComponentModel.DataAnnotations;

namespace WaiCoach.Api.DTOs.Admin;

public class PagedResult<T>
{
    public List<T> Items { get; set; } = new();
    public int Page { get; set; }
    public int PageSize { get; set; }
    public int TotalCount { get; set; }
}

public class AdminDashboardSummaryDto
{
    public int TotalParticipants { get; set; }
    public int ActiveParticipants { get; set; }
    public int SessionsCompleted { get; set; }
    public double? AverageScore { get; set; }
    public double CompletionRate { get; set; }
    public List<RoleProgressDto> RoleProgress { get; set; } = new();
    public List<RecentSessionDto> RecentSessions { get; set; } = new();
    public List<TrendPointDto> ScoreTrend { get; set; } = new();
}

public class RoleProgressDto
{
    public string Role { get; set; } = string.Empty;
    public int Participants { get; set; }
    public int CompletedSessions { get; set; }
    public double? AverageScore { get; set; }
}

public class RecentSessionDto
{
    public Guid SessionId { get; set; }
    public string ParticipantName { get; set; } = string.Empty;
    public string Role { get; set; } = string.Empty;
    public string ScenarioName { get; set; } = string.Empty;
    public DateTime StartedAt { get; set; }
    public string Status { get; set; } = string.Empty;
    public int? OverallScore { get; set; }
}

public class TrendPointDto
{
    public DateOnly Date { get; set; }
    public double? AverageScore { get; set; }
    public int CompletedSessions { get; set; }
    public int TotalSessions { get; set; }
}

public class ParticipantListItemDto
{
    public Guid Id { get; set; }
    public string Name { get; set; } = string.Empty;
    public string Email { get; set; } = string.Empty;
    public string Role { get; set; } = string.Empty;
    public string Team { get; set; } = string.Empty;
    public string EnrollmentStatus { get; set; } = string.Empty;
    public int SessionsCompleted { get; set; }
    public double? AverageScore { get; set; }
    public DateTime? LastSessionAt { get; set; }
    public string Status { get; set; } = string.Empty;
}

public class ParticipantDetailDto : ParticipantListItemDto
{
    public List<ParticipantSessionSummaryDto> Sessions { get; set; } = new();
    public List<EnrollmentDto> Enrollments { get; set; } = new();
}

public class ParticipantSessionSummaryDto
{
    public Guid SessionId { get; set; }
    public Guid ScenarioId { get; set; }
    public string ScenarioName { get; set; } = string.Empty;
    public DateTime StartedAt { get; set; }
    public DateTime? EndedAt { get; set; }
    public string Status { get; set; } = string.Empty;
    public int? OverallScore { get; set; }
    public string? CustomerSentiment { get; set; }
}

public class UpsertParticipantRequest
{
    [Required, MaxLength(200)]
    public string Name { get; set; } = string.Empty;

    [Required, EmailAddress, MaxLength(256)]
    public string Email { get; set; } = string.Empty;

    [Required, MaxLength(100)]
    public string Role { get; set; } = string.Empty;

    [MaxLength(100)]
    public string Team { get; set; } = string.Empty;

    [MaxLength(50)]
    public string Status { get; set; } = "Active";
}

public class BulkParticipantsRequest
{
    [Required, MinLength(1)]
    public List<UpsertParticipantRequest> Participants { get; set; } = new();
}

public class AdminScenarioDto
{
    public Guid Id { get; set; }
    public string Role { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public string Objective { get; set; } = string.Empty;
    public string Difficulty { get; set; } = string.Empty;
    public string PersonaName { get; set; } = string.Empty;
    public string PersonaRole { get; set; } = string.Empty;
    public string PersonaDescription { get; set; } = string.Empty;
    public string SystemPrompt { get; set; } = string.Empty;
    public List<string> GoldenRules { get; set; } = new();
    public int? DurationMinutes { get; set; }
    public string Status { get; set; } = "Active";
    public string CommunicationStyle { get; set; } = string.Empty;
    public string PersonaGender { get; set; } = "Neutral";
    public string? VoiceName { get; set; }
    public Guid? PersonaId { get; set; }
    public Guid? RubricId { get; set; }
    public Guid? KnowledgeBaseId { get; set; }
}

public class UpsertScenarioRequest
{
    [Required, MaxLength(100)]
    public string Role { get; set; } = string.Empty;

    [Required, MaxLength(300)]
    public string Name { get; set; } = string.Empty;

    [Required, MaxLength(1000)]
    public string Objective { get; set; } = string.Empty;

    [Required, MaxLength(50)]
    public string Difficulty { get; set; } = "Green";

    [Required, MaxLength(200)]
    public string PersonaName { get; set; } = string.Empty;

    [Required, MaxLength(200)]
    public string PersonaRole { get; set; } = string.Empty;

    [Required, MaxLength(1000)]
    public string PersonaDescription { get; set; } = string.Empty;

    [Required]
    public string SystemPrompt { get; set; } = string.Empty;

    [Required]
    public List<string> GoldenRules { get; set; } = new();

    public int? DurationMinutes { get; set; }

    [MaxLength(50)]
    public string Status { get; set; } = "Active";

    [MaxLength(500)]
    public string CommunicationStyle { get; set; } = string.Empty;

    [MaxLength(20)]
    public string PersonaGender { get; set; } = "Neutral";

    [MaxLength(100)]
    public string? VoiceName { get; set; }

    public Guid? PersonaId { get; set; }
    public Guid? RubricId { get; set; }
    public Guid? KnowledgeBaseId { get; set; }
}

public class GoldenRulesDto
{
    public Guid ScenarioId { get; set; }
    public string Role { get; set; } = string.Empty;
    public string ScenarioName { get; set; } = string.Empty;
    public List<string> GoldenRules { get; set; } = new();
}

public class UpdateGoldenRulesRequest
{
    [Required]
    public List<string> GoldenRules { get; set; } = new();
}

public class AdminSessionListItemDto
{
    public Guid SessionId { get; set; }
    public Guid ParticipantId { get; set; }
    public string ParticipantName { get; set; } = string.Empty;
    public string Role { get; set; } = string.Empty;
    public Guid ScenarioId { get; set; }
    public string ScenarioName { get; set; } = string.Empty;
    public DateTime StartedAt { get; set; }
    public DateTime? EndedAt { get; set; }
    public double? DurationMinutes { get; set; }
    public string Status { get; set; } = string.Empty;
    public int? OverallScore { get; set; }
    public string? CustomerSentiment { get; set; }
}

public class AdminReportSummaryDto
{
    public List<TrendPointDto> ScoreTrend { get; set; } = new();
    public List<TrendPointDto> CompletionTrend { get; set; } = new();
    public List<ScenarioUsageDto> ScenarioUsage { get; set; } = new();
    public List<RoleProgressDto> RolePerformance { get; set; } = new();
}

public class ScenarioUsageDto
{
    public Guid ScenarioId { get; set; }
    public string ScenarioName { get; set; } = string.Empty;
    public int SessionCount { get; set; }
    public int CompletedCount { get; set; }
    public double? AverageScore { get; set; }
}

public class EnrollmentDto
{
    public Guid Id { get; set; }
    public Guid ParticipantId { get; set; }
    public string ParticipantName { get; set; } = string.Empty;
    public Guid ScenarioId { get; set; }
    public string ScenarioName { get; set; } = string.Empty;
    public string Status { get; set; } = string.Empty;
    public DateTime EnrolledAt { get; set; }
}

public class CreateEnrollmentRequest
{
    [Required]
    public Guid ParticipantId { get; set; }

    [Required]
    public Guid ScenarioId { get; set; }
}

public class BulkEnrollmentRequest
{
    [Required, MinLength(1)]
    public List<Guid> ParticipantIds { get; set; } = new();

    [Required]
    public Guid ScenarioId { get; set; }
}
