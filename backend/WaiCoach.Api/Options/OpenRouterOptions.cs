namespace WaiCoach.Api.Options;

public class OpenRouterOptions
{
    public const string SectionName = "OpenRouter";

    public string ApiKey { get; set; } = string.Empty;
    public string Model { get; set; } = "openrouter/free";
    public int MaxTokens { get; set; } = 1024;
    public string BaseUrl { get; set; } = "https://openrouter.ai/api/v1";
    public string SiteUrl { get; set; } = "http://localhost:5173";
    public string AppName { get; set; } = "WAI Coach";
}
