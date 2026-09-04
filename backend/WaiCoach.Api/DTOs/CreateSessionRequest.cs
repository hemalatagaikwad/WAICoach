using System.ComponentModel.DataAnnotations;

namespace WaiCoach.Api.DTOs;

public class CreateSessionRequest
{
    [Required]
    public Guid ScenarioId { get; set; }

    public Guid? UserId { get; set; }
}
