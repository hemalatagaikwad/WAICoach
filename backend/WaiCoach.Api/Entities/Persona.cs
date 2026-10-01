namespace WaiCoach.Api.Entities;

/// <summary>Reusable AI customer persona master.</summary>
public class Persona
{
    public Guid Id { get; set; }
    public string Name { get; set; } = string.Empty;
    public string Title { get; set; } = string.Empty;
    public string Description { get; set; } = string.Empty;
    public string CommunicationStyle { get; set; } = string.Empty;
    /// <summary>Male, Female, or Neutral — used to pick a default Azure TTS voice.</summary>
    public string Gender { get; set; } = "Neutral";
    /// <summary>Optional Azure Speech voice override (e.g. en-US-GuyNeural).</summary>
    public string? VoiceName { get; set; }
    public Guid? RoleId { get; set; }
    public bool IsActive { get; set; } = true;

    public RoleMaster? Role { get; set; }
}
