namespace WaiCoach.Api.Options;

public class AzureOpenAIOptions
{
    public const string SectionName = "AzureOpenAI";

    public string ApiKey { get; set; } = string.Empty;
    public string Endpoint { get; set; } = string.Empty;
    /// <summary>Azure OpenAI deployment name (must match the resource, not the marketing model name).</summary>
    public string Model { get; set; } = "gpt-5-mini";
    public int MaxTokens { get; set; } = 1024;
    /// <summary>Used with the classic /openai/deployments/{{name}} URL.</summary>
    public string ApiVersion { get; set; } = "2024-08-01-preview";
}
