using Microsoft.Extensions.Options;
using WaiCoach.Api.Options;

namespace WaiCoach.Api.Services.Knowledge;

public interface IKnowledgeRetrievalService
{
    Task<IReadOnlyList<KnowledgeSearchHit>> RetrieveForConversationAsync(
        Guid knowledgeBaseId,
        string query,
        CancellationToken cancellationToken = default);
}

/// <summary>
/// Query-time RAG only. Ingestion lives in <see cref="IKnowledgeIngestionService"/>.
/// Milestone mode: company facts the fictional customer would know — not coach hints.
/// </summary>
public sealed class KnowledgeRetrievalService : IKnowledgeRetrievalService
{
    private readonly IKnowledgeSearchService _search;
    private readonly IEmbeddingService _embeddings;
    private readonly RagOptions _rag;
    private readonly ILogger<KnowledgeRetrievalService> _logger;

    public KnowledgeRetrievalService(
        IKnowledgeSearchService search,
        IEmbeddingService embeddings,
        IOptions<RagOptions> rag,
        ILogger<KnowledgeRetrievalService> logger)
    {
        _search = search;
        _embeddings = embeddings;
        _rag = rag.Value;
        _logger = logger;
    }

    public async Task<IReadOnlyList<KnowledgeSearchHit>> RetrieveForConversationAsync(
        Guid knowledgeBaseId,
        string query,
        CancellationToken cancellationToken = default)
    {
        if (knowledgeBaseId == Guid.Empty || string.IsNullOrWhiteSpace(query))
        {
            return Array.Empty<KnowledgeSearchHit>();
        }

        if (!_search.IsConfigured || !_embeddings.IsConfigured)
        {
            _logger.LogWarning(
                "RAG retrieval skipped because search or embeddings are not configured. KnowledgeBaseId={KnowledgeBaseId}",
                knowledgeBaseId);
            return Array.Empty<KnowledgeSearchHit>();
        }

        var topK = Math.Clamp(_rag.TopK, 1, 20);
        float[] vector;
        try
        {
            vector = await _embeddings.EmbedAsync(query.Trim(), cancellationToken);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Embedding failed; continuing conversation without company knowledge.");
            return Array.Empty<KnowledgeSearchHit>();
        }

        IReadOnlyList<KnowledgeSearchHit> hits;
        try
        {
            hits = await _search.SearchAsync(knowledgeBaseId, vector, topK, cancellationToken);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Knowledge search failed; continuing conversation without company knowledge.");
            return Array.Empty<KnowledgeSearchHit>();
        }

        return CapContext(hits, _rag.MaxContextCharacters);
    }

    internal static IReadOnlyList<KnowledgeSearchHit> CapContext(
        IReadOnlyList<KnowledgeSearchHit> hits,
        int maxContextCharacters)
    {
        if (maxContextCharacters <= 0 || hits.Count == 0)
        {
            return Array.Empty<KnowledgeSearchHit>();
        }

        var selected = new List<KnowledgeSearchHit>();
        var used = 0;
        foreach (var hit in hits)
        {
            if (string.IsNullOrWhiteSpace(hit.Content))
            {
                continue;
            }

            var remaining = maxContextCharacters - used;
            if (remaining <= 0)
            {
                break;
            }

            var content = hit.Content.Trim();
            if (content.Length > remaining)
            {
                content = content[..remaining].TrimEnd() + "…";
            }

            selected.Add(new KnowledgeSearchHit
            {
                ChunkId = hit.ChunkId,
                KnowledgeBaseId = hit.KnowledgeBaseId,
                DocumentId = hit.DocumentId,
                DocumentName = hit.DocumentName,
                ChunkIndex = hit.ChunkIndex,
                Content = content,
                Score = hit.Score
            });
            used += content.Length;
        }

        return selected;
    }
}

/// <summary>
/// Phase 2B injection mode: <c>CustomerCompanyFacts</c>.
/// Retrieved chunks are labeled as facts this fictional customer would know.
/// They are not coach/hint text and must not break character.
/// A later milestone can add a CoachHints mode without changing retrieval.
/// </summary>
public static class KnowledgePromptBuilder
{
    public const string CompanyFactsMarker = "Company knowledge the customer would reasonably know";

    public static string AppendCompanyFacts(
        string systemPrompt,
        IReadOnlyList<KnowledgeSearchHit>? hits,
        bool asInterviewer = false)
    {
        if (hits is null || hits.Count == 0)
        {
            return systemPrompt;
        }

        if (asInterviewer)
        {
            var interviewBlock = new System.Text.StringBuilder();
            interviewBlock.AppendLine();
            interviewBlock.AppendLine();
            interviewBlock.AppendLine("Company knowledge the interviewer would reasonably know:");
            interviewBlock.AppendLine("Stay in character. Use these only if they help you ask or answer as the interviewer.");
            interviewBlock.AppendLine("Do not coach the candidate. Do not mention documents, knowledge bases, or sources.");
            foreach (var hit in hits)
            {
                interviewBlock.AppendLine();
                interviewBlock.AppendLine($"[{hit.DocumentName} #{hit.ChunkIndex} id={hit.ChunkId}]");
                interviewBlock.AppendLine(hit.Content);
            }

            return systemPrompt + interviewBlock;
        }

        var block = new System.Text.StringBuilder();
        block.AppendLine();
        block.AppendLine();
        block.AppendLine($"{CompanyFactsMarker}:");
        block.AppendLine("Stay in character. Use these only if they help you answer as the customer.");
        block.AppendLine("Do not coach the employee. Do not mention documents, knowledge bases, or sources.");
        foreach (var hit in hits)
        {
            block.AppendLine();
            block.AppendLine($"[{hit.DocumentName} #{hit.ChunkIndex} id={hit.ChunkId}]");
            block.AppendLine(hit.Content);
        }

        return systemPrompt + block;
    }
}
