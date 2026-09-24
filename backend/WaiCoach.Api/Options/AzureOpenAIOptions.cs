namespace WaiCoach.Api.Options;

public class AzureOpenAIOptions
{
    public const string SectionName = "AzureOpenAI";

    public string ApiKey { get; set; } = string.Empty;
    public string Endpoint { get; set; } = string.Empty;
    /// <summary>Azure OpenAI deployment name (must match the resource, not the marketing model name).</summary>
    public string Model { get; set; } = "gpt-5.4-mini";
    public int MaxTokens { get; set; } = 1024;
    /// <summary>Used with the classic /openai/deployments/{{name}} URL.</summary>
    public string ApiVersion { get; set; } = "2024-08-01-preview";

    /// <summary>Azure OpenAI embedding deployment name (e.g. text-embedding-3-small).</summary>
    public string EmbeddingDeployment { get; set; } = string.Empty;

    /// <summary>Optional override. Empty = use Endpoint.</summary>
    public string EmbeddingEndpoint { get; set; } = string.Empty;

    /// <summary>Vector size for the embedding deployment (1536 for ada-002 / 3-small).</summary>
    public int EmbeddingDimensions { get; set; } = 1536;
}
