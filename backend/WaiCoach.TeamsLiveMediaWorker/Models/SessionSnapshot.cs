namespace WaiCoach.TeamsLiveMediaWorker.Models;

public sealed class SessionSnapshot
{
    public Guid Id { get; set; }
    public string Status { get; set; } = string.Empty;
    public SessionScenarioSnapshot? Scenario { get; set; }
    public List<SessionMessageSnapshot> Messages { get; set; } = [];
}

public sealed class SessionScenarioSnapshot
{
    public string? PersonaName { get; set; }
    public string? PersonaRole { get; set; }
    public string? PersonaGender { get; set; }
    public string? VoiceName { get; set; }
    public string? CustomerVoiceName { get; set; }
}

public sealed class SessionMessageSnapshot
{
    public string SenderType { get; set; } = string.Empty;
    public string Message { get; set; } = string.Empty;
}
