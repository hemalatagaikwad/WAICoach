using WaiCoach.Api.Services.Knowledge;

namespace WaiCoach.Api.Tests;

internal sealed class FakeKnowledgeSearchService : IKnowledgeSearchService
{
    public bool Configured { get; set; } = true;
    public bool IsConfigured => Configured;
    public List<KnowledgeSearchHit> Hits { get; } = new();
    public List<KnowledgeChunkRecord> Upserted { get; } = new();
    public Guid LastKnowledgeBaseId { get; private set; }
    public float[]? LastVector { get; private set; }
    public int LastTopK { get; private set; }

    public Task EnsureIndexAsync(CancellationToken cancellationToken = default) => Task.CompletedTask;

    public Task UpsertChunksAsync(IReadOnlyList<KnowledgeChunkRecord> chunks, CancellationToken cancellationToken = default)
    {
        Upserted.AddRange(chunks);
        return Task.CompletedTask;
    }

    public Task DeleteDocumentChunksAsync(Guid knowledgeBaseId, Guid documentId, CancellationToken cancellationToken = default)
        => Task.CompletedTask;

    public Task<IReadOnlyList<KnowledgeSearchHit>> SearchAsync(
        Guid knowledgeBaseId,
        float[] queryVector,
        int topK,
        CancellationToken cancellationToken = default)
    {
        LastKnowledgeBaseId = knowledgeBaseId;
        LastVector = queryVector;
        LastTopK = topK;
        return Task.FromResult<IReadOnlyList<KnowledgeSearchHit>>(Hits.Take(topK).ToList());
    }
}

internal sealed class FakeEmbeddingService : IEmbeddingService
{
    public bool IsConfigured { get; set; } = true;
    public float[] Vector { get; set; } = [0.1f];
    public string? LastInput { get; private set; }
    public List<string> BatchInputs { get; } = new();

    public Task<float[]> EmbedAsync(string text, CancellationToken cancellationToken = default)
    {
        LastInput = text;
        return Task.FromResult(Vector);
    }

    public Task<IReadOnlyList<float[]>> EmbedManyAsync(IReadOnlyList<string> texts, CancellationToken cancellationToken = default)
    {
        BatchInputs.AddRange(texts);
        return Task.FromResult<IReadOnlyList<float[]>>(texts.Select(_ => Vector).ToList());
    }
}

internal sealed class FakeKnowledgeRetrievalService : IKnowledgeRetrievalService
{
    public List<KnowledgeSearchHit> Hits { get; } = new();
    public int CallCount { get; private set; }
    public Guid LastKnowledgeBaseId { get; private set; }
    public string? LastQuery { get; private set; }

    public Task<IReadOnlyList<KnowledgeSearchHit>> RetrieveForConversationAsync(
        Guid knowledgeBaseId,
        string query,
        CancellationToken cancellationToken = default)
    {
        CallCount++;
        LastKnowledgeBaseId = knowledgeBaseId;
        LastQuery = query;
        return Task.FromResult<IReadOnlyList<KnowledgeSearchHit>>(Hits);
    }
}
