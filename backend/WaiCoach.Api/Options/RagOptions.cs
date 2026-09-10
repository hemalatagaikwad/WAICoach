namespace WaiCoach.Api.Options;

public sealed class RagOptions
{
    public const string SectionName = "Rag";

    /// <summary>
    /// Master switch. When false, ConversationAiService is unchanged.
    /// </summary>
    public bool Enabled { get; set; }

    public int TopK { get; set; } = 4;

    public int MaxContextCharacters { get; set; } = 3000;

    public int ChunkSizeCharacters { get; set; } = 800;

    public int ChunkOverlapCharacters { get; set; } = 100;
}

public sealed class AzureSearchOptions
{
    public const string SectionName = "AzureSearch";

    public string Endpoint { get; set; } = string.Empty;
    public string ApiKey { get; set; } = string.Empty;
    public string IndexName { get; set; } = "waicoach-knowledge";
}
