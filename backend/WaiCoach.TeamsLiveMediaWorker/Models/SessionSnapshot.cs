namespace WaiCoach.TeamsLiveMediaWorker.Models;

public sealed class SessionSnapshot
{
    public Guid Id { get; set; }
    public string Status { get; set; } = string.Empty;
    public List<SessionMessageSnapshot> Messages { get; set; } = [];
}

public sealed class SessionMessageSnapshot
{
    public string SenderType { get; set; } = string.Empty;
    public string Message { get; set; } = string.Empty;
}
