namespace WaiCoach.Api.Entities;

public class Scenario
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
    public string GoldenRules { get; set; } = string.Empty;
    /// <summary>Expected practice duration in minutes (admin library).</summary>
    public int? DurationMinutes { get; set; }
    /// <summary>Active or Inactive.</summary>
    public string Status { get; set; } = "Active";
    /// <summary>RolePlay keeps customer coaching. Interview is interview practice only.</summary>
    public string PracticeType { get; set; } = ScenarioPracticeTypes.RolePlay;
    /// <summary>Male, Female, or Neutral — customer voice gender for this scenario.</summary>
    public string PersonaGender { get; set; } = "Neutral";
    /// <summary>Optional Azure Speech voice override for the customer persona.</summary>
    public string? VoiceName { get; set; }
    public Guid? PersonaId { get; set; }
    public Guid? RubricId { get; set; }
    public Guid? KnowledgeBaseId { get; set; }

    public Persona? Persona { get; set; }
    public Rubric? Rubric { get; set; }
    public KnowledgeBase? KnowledgeBase { get; set; }
    public ICollection<PracticeSession> PracticeSessions { get; set; } = new List<PracticeSession>();
}
