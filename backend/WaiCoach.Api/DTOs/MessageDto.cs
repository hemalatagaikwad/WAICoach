namespace WaiCoach.Api.DTOs;

public class MessageDto
{
    public Guid Id { get; set; }
    public string SenderType { get; set; } = string.Empty;
    public string Message { get; set; } = string.Empty;
    public DateTime CreatedAt { get; set; }
}
