using Azure;
using Azure.Search.Documents;
using Azure.Search.Documents.Indexes;
using Azure.Search.Documents.Indexes.Models;
using Azure.Search.Documents.Models;
using Microsoft.Extensions.Options;
using WaiCoach.Api.Options;

namespace WaiCoach.Api.Services.Knowledge;

/// <summary>
/// Azure AI Search adapter. SDK types stay in this class.
/// </summary>
public sealed class AzureAiSearchClient : IKnowledgeSearchService
{
    public const string VectorFieldName = "contentVector";
    public const string VectorProfileName = "knowledge-vector-profile";
    public const string VectorAlgorithmName = "knowledge-hnsw";

    private readonly AzureSearchOptions _search;
    private readonly AzureOpenAIOptions _azureOpenAI;
    private readonly ILogger<AzureAiSearchClient> _logger;
    private readonly SearchIndexClient? _indexClient;
    private readonly SearchClient? _searchClient;
    private readonly SemaphoreSlim _indexLock = new(1, 1);
    private bool _indexReady;

    public AzureAiSearchClient(
        IOptions<AzureSearchOptions> search,
        IOptions<AzureOpenAIOptions> azureOpenAI,
        ILogger<AzureAiSearchClient> logger)
    {
        _search = search.Value;
        _azureOpenAI = azureOpenAI.Value;
        _logger = logger;

        if (!IsConfigured)
        {
            return;
        }

        var endpoint = new Uri(_search.Endpoint.Trim());
        var credential = new AzureKeyCredential(_search.ApiKey);
        _indexClient = new SearchIndexClient(endpoint, credential);
        _searchClient = new SearchClient(endpoint, _search.IndexName, credential);
    }

    public bool IsConfigured =>
        !string.IsNullOrWhiteSpace(_search.Endpoint)
        && !string.IsNullOrWhiteSpace(_search.ApiKey)
        && !string.IsNullOrWhiteSpace(_search.IndexName)
        && Uri.TryCreate(_search.Endpoint, UriKind.Absolute, out _);

    public async Task EnsureIndexAsync(CancellationToken cancellationToken = default)
    {
        EnsureReady();
        if (_indexReady)
        {
            return;
        }

        await _indexLock.WaitAsync(cancellationToken);
        try
        {
            if (_indexReady)
            {
                return;
            }

            var index = CreateIndexDefinition(_search.IndexName, _azureOpenAI.EmbeddingDimensions);
            await _indexClient!.CreateOrUpdateIndexAsync(index, cancellationToken: cancellationToken);
            _indexReady = true;
            _logger.LogInformation("Azure AI Search index {IndexName} is ready.", _search.IndexName);
        }
        finally
        {
            _indexLock.Release();
        }
    }

    public async Task UpsertChunksAsync(
        IReadOnlyList<KnowledgeChunkRecord> chunks,
        CancellationToken cancellationToken = default)
    {
        EnsureReady();
        if (chunks.Count == 0)
        {
            return;
        }

        await EnsureIndexAsync(cancellationToken);
        var documents = chunks.Select(ToSearchDocument).ToList();
        var result = await _searchClient!.MergeOrUploadDocumentsAsync(documents, cancellationToken: cancellationToken);
        var failed = result.Value.Results.Count(r => !r.Succeeded);
        if (failed > 0)
        {
            throw new InvalidOperationException($"Azure AI Search rejected {failed} knowledge chunk(s).");
        }
    }

    public async Task DeleteDocumentChunksAsync(
        Guid knowledgeBaseId,
        Guid documentId,
        CancellationToken cancellationToken = default)
    {
        EnsureReady();
        await EnsureIndexAsync(cancellationToken);
        var options = new SearchOptions
        {
            Filter = DocumentFilter(knowledgeBaseId, documentId),
            Size = 1000,
            Select = { "id" }
        };

        var ids = new List<string>();
        var response = await _searchClient!.SearchAsync<SearchDocument>("*", options, cancellationToken);
        await foreach (var result in response.Value.GetResultsAsync())
        {
            if (result.Document.TryGetValue("id", out var idObj) && idObj is string id)
            {
                ids.Add(id);
            }
        }

        if (ids.Count == 0)
        {
            return;
        }

        var deletes = ids.Select(id => new SearchDocument { ["id"] = id }).ToList();
        await _searchClient.DeleteDocumentsAsync(deletes, cancellationToken: cancellationToken);
    }

    public async Task<IReadOnlyList<KnowledgeSearchHit>> SearchAsync(
        Guid knowledgeBaseId,
        float[] queryVector,
        int topK,
        CancellationToken cancellationToken = default)
    {
        EnsureReady();
        if (queryVector.Length == 0 || topK <= 0)
        {
            return Array.Empty<KnowledgeSearchHit>();
        }

        await EnsureIndexAsync(cancellationToken);
        var options = BuildSearchOptions(knowledgeBaseId, queryVector, topK);
        var response = await _searchClient!.SearchAsync<SearchDocument>(null, options, cancellationToken);
        var hits = new List<KnowledgeSearchHit>();
        await foreach (var result in response.Value.GetResultsAsync())
        {
            hits.Add(ToHit(result));
        }

        return hits;
    }

    internal static SearchOptions BuildSearchOptions(Guid knowledgeBaseId, float[] queryVector, int topK)
    {
        var options = new SearchOptions
        {
            Size = topK,
            Filter = KnowledgeBaseFilter(knowledgeBaseId),
            VectorSearch = new VectorSearchOptions
            {
                Queries =
                {
                    new VectorizedQuery(queryVector)
                    {
                        KNearestNeighborsCount = topK,
                        Fields = { VectorFieldName }
                    }
                }
            }
        };
        options.Select.Add("id");
        options.Select.Add("knowledgeBaseId");
        options.Select.Add("documentId");
        options.Select.Add("documentName");
        options.Select.Add("chunkIndex");
        options.Select.Add("content");
        return options;
    }

    internal static string KnowledgeBaseFilter(Guid knowledgeBaseId)
        => $"knowledgeBaseId eq '{knowledgeBaseId}'";

    internal static string DocumentFilter(Guid knowledgeBaseId, Guid documentId)
        => $"knowledgeBaseId eq '{knowledgeBaseId}' and documentId eq '{documentId}'";

    internal static SearchIndex CreateIndexDefinition(string indexName, int dimensions)
    {
        var vectorSearch = new VectorSearch();
        vectorSearch.Algorithms.Add(new HnswAlgorithmConfiguration(VectorAlgorithmName));
        vectorSearch.Profiles.Add(new VectorSearchProfile(VectorProfileName, VectorAlgorithmName));

        return new SearchIndex(indexName)
        {
            Fields =
            {
                new SimpleField("id", SearchFieldDataType.String) { IsKey = true },
                new SimpleField("knowledgeBaseId", SearchFieldDataType.String) { IsFilterable = true },
                new SimpleField("documentId", SearchFieldDataType.String) { IsFilterable = true },
                new SearchableField("documentName") { IsFilterable = true },
                new SimpleField("chunkIndex", SearchFieldDataType.Int32) { IsFilterable = true, IsSortable = true },
                new SearchableField("content"),
                new SearchField(VectorFieldName, SearchFieldDataType.Collection(SearchFieldDataType.Single))
                {
                    IsSearchable = true,
                    VectorSearchDimensions = dimensions,
                    VectorSearchProfileName = VectorProfileName
                }
            },
            VectorSearch = vectorSearch
        };
    }

    internal static SearchDocument ToSearchDocument(KnowledgeChunkRecord chunk)
        => new()
        {
            ["id"] = chunk.Id,
            ["knowledgeBaseId"] = chunk.KnowledgeBaseId.ToString(),
            ["documentId"] = chunk.DocumentId.ToString(),
            ["documentName"] = chunk.DocumentName,
            ["chunkIndex"] = chunk.ChunkIndex,
            ["content"] = chunk.Content,
            [VectorFieldName] = chunk.Vector
        };

    private static KnowledgeSearchHit ToHit(SearchResult<SearchDocument> result)
    {
        var doc = result.Document;
        return new KnowledgeSearchHit
        {
            ChunkId = GetString(doc, "id"),
            KnowledgeBaseId = Guid.TryParse(GetString(doc, "knowledgeBaseId"), out var kb) ? kb : Guid.Empty,
            DocumentId = Guid.TryParse(GetString(doc, "documentId"), out var documentId) ? documentId : Guid.Empty,
            DocumentName = GetString(doc, "documentName"),
            ChunkIndex = doc.TryGetValue("chunkIndex", out var indexObj) && indexObj is int index ? index : 0,
            Content = GetString(doc, "content"),
            Score = result.Score
        };
    }

    private static string GetString(SearchDocument document, string name)
        => document.TryGetValue(name, out var value) ? value?.ToString() ?? string.Empty : string.Empty;

    private void EnsureReady()
    {
        if (IsConfigured && _searchClient is not null && _indexClient is not null)
        {
            return;
        }

        throw new InvalidOperationException(
            "Azure AI Search is not configured. Set AzureSearch:Endpoint, AzureSearch:ApiKey, and AzureSearch:IndexName.");
    }
}
