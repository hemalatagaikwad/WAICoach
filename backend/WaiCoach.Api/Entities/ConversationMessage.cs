namespace WaiCoach.Api.Entities;

public class ConversationMessage
{
    public Guid Id { get; set; }
    public Guid SessionId { get; set; }
    public string SenderType { get; set; } = string.Empty;
    public string Message { get; set; } = string.Empty;
    public DateTime CreatedAt { get; set; }

    public PracticeSession Session { get; set; } = null!;
}
