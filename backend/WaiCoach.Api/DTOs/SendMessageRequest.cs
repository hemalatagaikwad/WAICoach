using System.ComponentModel.DataAnnotations;

namespace WaiCoach.Api.DTOs;

public class SendMessageRequest
{
    [Required]
    [MinLength(1)]
    [MaxLength(4000)]
    public string Message { get; set; } = string.Empty;
}
