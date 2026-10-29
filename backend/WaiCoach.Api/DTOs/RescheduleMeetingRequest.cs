using System.ComponentModel.DataAnnotations;

namespace WaiCoach.Api.DTOs;

public class RescheduleMeetingRequest
{
    [Required]
    public DateTime ScheduledAt { get; set; }
}
