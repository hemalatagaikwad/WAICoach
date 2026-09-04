namespace WaiCoach.Api.DTOs;

public class SessionDto
{
    public Guid Id { get; set; }
    public Guid UserId { get; set; }
    public Guid ScenarioId { get; set; }
    public DateTime StartedAt { get; set; }
    public DateTime? EndedAt { get; set; }
    public string Status { get; set; } = string.Empty;
    public ScenarioDto? Scenario { get; set; }
    public List<MessageDto> Messages { get; set; } = new();
}
