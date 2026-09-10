using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using WaiCoach.Api.Data;
using WaiCoach.Api.Entities;
using WaiCoach.Api.Options;

namespace WaiCoach.Api.Services.Knowledge;

public interface IKnowledgeIngestionService
{
    Task<KnowledgeDocument> IngestAsync(
        Guid knowledgeBaseId,
        string fileName,
        string contentType,
        Stream content,
        CancellationToken cancellationToken = default);
}

public sealed class KnowledgeIngestionService : IKnowledgeIngestionService
{
    public const int MaxFileBytes = 2 * 1024 * 1024;

    private readonly WaiCoachDbContext _db;
    private readonly IKnowledgeSearchService _search;
    private readonly IEmbeddingService _embeddings;
    private readonly RagOptions _rag;
    private readonly ILogger<KnowledgeIngestionService> _logger;

    public KnowledgeIngestionService(
        WaiCoachDbContext db,
        IKnowledgeSearchService search,
        IEmbeddingService embeddings,
        IOptions<RagOptions> rag,
        ILogger<KnowledgeIngestionService> logger)
    {
        _db = db;
        _search = search;
        _embeddings = embeddings;
        _rag = rag.Value;
        _logger = logger;
    }

    public async Task<KnowledgeDocument> IngestAsync(
        Guid knowledgeBaseId,
        string fileName,
        string contentType,
        Stream content,
        CancellationToken cancellationToken = default)
    {
        if (!_search.IsConfigured || !_embeddings.IsConfigured)
        {
            throw new KnowledgeIngestionException(
                "Document ingestion requires AzureSearch and AzureOpenAI embedding settings.");
        }

        var knowledgeBase = await _db.KnowledgeBases
            .FirstOrDefaultAsync(k => k.Id == knowledgeBaseId, cancellationToken)
            ?? throw new KnowledgeIngestionException("Knowledge base not found.");

        await using var buffer = new MemoryStream();
        await content.CopyToAsync(buffer, cancellationToken);
        if (buffer.Length == 0)
        {
            throw new KnowledgeIngestionException("The uploaded file is empty.");
        }

        if (buffer.Length > MaxFileBytes)
        {
            throw new KnowledgeIngestionException($"File exceeds the {MaxFileBytes / (1024 * 1024)} MB upload limit.");
        }

        buffer.Position = 0;
        var text = KnowledgeTextExtractor.Extract(fileName, buffer);
        if (string.IsNullOrWhiteSpace(text))
        {
            throw new KnowledgeIngestionException("No text could be extracted from the document.");
        }

        var chunks = TextChunker.Chunk(text, _rag.ChunkSizeCharacters, _rag.ChunkOverlapCharacters);
        if (chunks.Count == 0)
        {
            throw new KnowledgeIngestionException("The document produced no searchable chunks.");
        }

        var document = new KnowledgeDocument
        {
            Id = Guid.NewGuid(),
            KnowledgeBaseId = knowledgeBase.Id,
            FileName = Path.GetFileName(fileName),
            ContentType = string.IsNullOrWhiteSpace(contentType) ? "text/plain" : contentType,
            Status = "Pending",
            CreatedAt = DateTime.UtcNow,
            UpdatedAt = DateTime.UtcNow
        };
        _db.KnowledgeDocuments.Add(document);
        await _db.SaveChangesAsync(cancellationToken);

        try
        {
            var vectors = await _embeddings.EmbedManyAsync(chunks, cancellationToken);
            if (vectors.Count != chunks.Count)
            {
                throw new KnowledgeIngestionException("Embedding count did not match chunk count.");
            }

            var records = new List<KnowledgeChunkRecord>(chunks.Count);
            for (var i = 0; i < chunks.Count; i++)
            {
                records.Add(new KnowledgeChunkRecord
                {
                    Id = $"{document.Id:N}-{i}",
                    KnowledgeBaseId = knowledgeBase.Id,
                    DocumentId = document.Id,
                    DocumentName = document.FileName,
                    ChunkIndex = i,
                    Content = chunks[i],
                    Vector = vectors[i]
                });
            }

            await _search.UpsertChunksAsync(records, cancellationToken);
            document.Status = "Ready";
            document.ChunkCount = records.Count;
            document.ErrorMessage = null;
            document.UpdatedAt = DateTime.UtcNow;
            await _db.SaveChangesAsync(cancellationToken);
            _logger.LogInformation(
                "Ingested knowledge document {FileName} into {KnowledgeBase} with {ChunkCount} chunks.",
                document.FileName,
                knowledgeBase.Name,
                records.Count);
            return document;
        }
        catch (Exception ex) when (ex is not KnowledgeIngestionException)
        {
            document.Status = "Failed";
            document.ErrorMessage = Truncate(ex.Message);
            document.UpdatedAt = DateTime.UtcNow;
            await _db.SaveChangesAsync(cancellationToken);
            throw new KnowledgeIngestionException("Document ingestion failed.", ex);
        }
        catch (KnowledgeIngestionException ex)
        {
            document.Status = "Failed";
            document.ErrorMessage = Truncate(ex.Message);
            document.UpdatedAt = DateTime.UtcNow;
            await _db.SaveChangesAsync(cancellationToken);
            throw;
        }
    }

    private static string Truncate(string value, int maxLength = 1000)
        => string.IsNullOrEmpty(value) || value.Length <= maxLength ? value : value[..maxLength];
}
