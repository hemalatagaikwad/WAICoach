namespace WaiCoach.Api.Entities;

/// <summary>Golden Rules / scoring rubric master.</summary>
public class Rubric
{
    public Guid Id { get; set; }
    public string Name { get; set; } = string.Empty;
    public string Description { get; set; } = string.Empty;
    /// <summary>JSON array of rule strings.</summary>
    public string RulesJson { get; set; } = "[]";
    public Guid? RoleId { get; set; }
    public bool IsActive { get; set; } = true;

    public RoleMaster? Role { get; set; }
}
