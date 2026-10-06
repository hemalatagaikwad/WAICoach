using System.ComponentModel.DataAnnotations;

namespace WaiCoach.Api.DTOs.Admin;

public class RoleDto
{
    public Guid Id { get; set; }
    public string Name { get; set; } = string.Empty;
    public string Description { get; set; } = string.Empty;
    public bool IsActive { get; set; }
}

public class UpsertRoleRequest
{
    [Required, MaxLength(100)]
    public string Name { get; set; } = string.Empty;

    [MaxLength(500)]
    public string Description { get; set; } = string.Empty;

    public bool IsActive { get; set; } = true;
}

public class CustomerGenderOptionDto
{
    public string Code { get; set; } = string.Empty;
    public string Label { get; set; } = string.Empty;
    public string DefaultVoiceName { get; set; } = string.Empty;
}

public class CustomerVoiceOptionDto
{
    public string VoiceName { get; set; } = string.Empty;
    public string Label { get; set; } = string.Empty;
    public string Gender { get; set; } = string.Empty;
}

public class PersonaDto
{
    public Guid Id { get; set; }
    public string Name { get; set; } = string.Empty;
    public string Title { get; set; } = string.Empty;
    public string Description { get; set; } = string.Empty;
    public string CommunicationStyle { get; set; } = string.Empty;
    public string Gender { get; set; } = "Neutral";
    public string? VoiceName { get; set; }
    public Guid? RoleId { get; set; }
    public string? RoleName { get; set; }
    public bool IsActive { get; set; }
}

public class UpsertPersonaRequest
{
    [Required, MaxLength(200)]
    public string Name { get; set; } = string.Empty;

    [Required, MaxLength(200)]
    public string Title { get; set; } = string.Empty;

    [Required, MaxLength(1000)]
    public string Description { get; set; } = string.Empty;

    [MaxLength(500)]
    public string CommunicationStyle { get; set; } = string.Empty;

    [MaxLength(20)]
    public string Gender { get; set; } = "Neutral";

    [MaxLength(100)]
    public string? VoiceName { get; set; }

    public Guid? RoleId { get; set; }
    public bool IsActive { get; set; } = true;
}

public class RubricDto
{
    public Guid Id { get; set; }
    public string Name { get; set; } = string.Empty;
    public string Description { get; set; } = string.Empty;
    public List<string> Rules { get; set; } = new();
    public Guid? RoleId { get; set; }
    public string? RoleName { get; set; }
    public bool IsActive { get; set; }
}

public class UpsertRubricRequest
{
    [Required, MaxLength(200)]
    public string Name { get; set; } = string.Empty;

    [MaxLength(1000)]
    public string Description { get; set; } = string.Empty;

    [Required]
    public List<string> Rules { get; set; } = new();

    public Guid? RoleId { get; set; }
    public bool IsActive { get; set; } = true;
}

public class DifficultyDto
{
    public string Code { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public string Description { get; set; } = string.Empty;
}

public class UpdateEnrollmentRequest
{
    [Required, MaxLength(50)]
    public string Status { get; set; } = "Enrolled";
}
