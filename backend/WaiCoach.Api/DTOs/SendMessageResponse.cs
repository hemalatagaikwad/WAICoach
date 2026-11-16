namespace WaiCoach.Api.DTOs;

public class SendMessageResponse
{
    public MessageDto UserMessage { get; set; } = null!;
    public MessageDto AiMessage { get; set; } = null!;

    /// <summary>True when the coach has just closed an interview, so the live call can end after speaking.</summary>
    public bool EndsInterview { get; set; }
}
