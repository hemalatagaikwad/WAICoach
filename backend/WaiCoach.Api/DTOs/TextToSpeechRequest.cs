using System.ComponentModel.DataAnnotations;

namespace WaiCoach.Api.DTOs;

public class TextToSpeechRequest
{
    [Required]
    [MinLength(1)]
    [MaxLength(2000)]
    public string Text { get; set; } = string.Empty;

    [MaxLength(100)]
    public string? VoiceName { get; set; }
}
