namespace WaiCoach.Api.Entities;

/// <summary>Reusable AI customer persona master.</summary>
public class Persona
{
    public Guid Id { get; set; }
    public string Name { get; set; } = string.Empty;
    public string Title { get; set; } = string.Empty;
    public string Description { get; set; } = string.Empty;
    public string CommunicationStyle { get; set; } = string.Empty;
    public Guid? RoleId { get; set; }
    public bool IsActive { get; set; } = true;

    public RoleMaster? Role { get; set; }
}
