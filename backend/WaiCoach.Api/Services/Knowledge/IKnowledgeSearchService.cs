namespace WaiCoach.Api.Services.Knowledge;

public sealed class KnowledgeSearchHit
{
    public string ChunkId { get; init; } = string.Empty;
    public Guid KnowledgeBaseId { get; init; }
    public Guid DocumentId { get; init; }
    public string DocumentName { get; init; } = string.Empty;
    public int ChunkIndex { get; init; }
    public string Content { get; init; } = string.Empty;
    public double? Score { get; init; }
}

public sealed class KnowledgeChunkRecord
{
    public string Id { get; init; } = string.Empty;
    public Guid KnowledgeBaseId { get; init; }
    public Guid DocumentId { get; init; }
    public string DocumentName { get; init; } = string.Empty;
    public int ChunkIndex { get; init; }
    public string Content { get; init; } = string.Empty;
    public float[] Vector { get; init; } = [];
}

public interface IKnowledgeSearchService
{
    bool IsConfigured { get; }

    Task EnsureIndexAsync(CancellationToken cancellationToken = default);

    Task UpsertChunksAsync(
        IReadOnlyList<KnowledgeChunkRecord> chunks,
        CancellationToken cancellationToken = default);

    Task DeleteDocumentChunksAsync(
        Guid knowledgeBaseId,
        Guid documentId,
        CancellationToken cancellationToken = default);

    Task<IReadOnlyList<KnowledgeSearchHit>> SearchAsync(
        Guid knowledgeBaseId,
        float[] queryVector,
        int topK,
        CancellationToken cancellationToken = default);
}

public interface IEmbeddingService
{
    bool IsConfigured { get; }

    Task<float[]> EmbedAsync(string text, CancellationToken cancellationToken = default);

    Task<IReadOnlyList<float[]>> EmbedManyAsync(
        IReadOnlyList<string> texts,
        CancellationToken cancellationToken = default);
}
