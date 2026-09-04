using System.ComponentModel.DataAnnotations;

namespace WaiCoach.Api.DTOs;

public class ScheduleMeetingRequest
{
    [Required]
    [MaxLength(200)]
    public string Title { get; set; } = string.Empty;

    [Required]
    public DateTime ScheduledAt { get; set; }

    [Required]
    public Guid ScenarioId { get; set; }

    [Required]
    public Guid UserId { get; set; }

    [EmailAddress]
    public string? AttendeeEmail { get; set; }
}
