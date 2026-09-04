namespace WaiCoach.Api.Entities;

/// <summary>Job-role master used by scenarios, participants, and rubrics.</summary>
public class RoleMaster
{
    public Guid Id { get; set; }
    public string Name { get; set; } = string.Empty;
    public string Description { get; set; } = string.Empty;
    /// <summary>Soft-delete flag. False = inactive / archived.</summary>
    public bool IsActive { get; set; } = true;

    public ICollection<Persona> Personas { get; set; } = new List<Persona>();
    public ICollection<Rubric> Rubrics { get; set; } = new List<Rubric>();
}
