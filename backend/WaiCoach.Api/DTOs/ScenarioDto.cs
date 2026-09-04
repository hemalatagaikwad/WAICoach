namespace WaiCoach.Api.DTOs;

public class ScenarioDto
{
    public Guid Id { get; set; }
    public string Role { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public string Objective { get; set; } = string.Empty;
    public string Difficulty { get; set; } = string.Empty;
    public string PersonaName { get; set; } = string.Empty;
    public string PersonaRole { get; set; } = string.Empty;
    public string PersonaDescription { get; set; } = string.Empty;
    public List<string> GoldenRules { get; set; } = new();
}
