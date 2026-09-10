using Azure.Search.Documents.Indexes.Models;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using WaiCoach.Api.Options;
using WaiCoach.Api.Services.Knowledge;

namespace WaiCoach.Api.Tests;

public class AzureAiSearchClientTests
{
    [Fact]
    public void IsConfigured_FalseWhenSettingsMissing()
    {
        var client = new AzureAiSearchClient(
            MsOptions.Create(new AzureSearchOptions()),
            MsOptions.Create(new AzureOpenAIOptions()),
            NullLogger<AzureAiSearchClient>.Instance);

        Assert.False(client.IsConfigured);
    }

    [Fact]
    public void KnowledgeBaseFilter_IsODataSafeGuid()
    {
        var id = Guid.Parse("aaaaaaaa-bbbb-cccc-dddd-eeeeeeeeeeee");
        Assert.Equal("knowledgeBaseId eq 'aaaaaaaa-bbbb-cccc-dddd-eeeeeeeeeeee'", AzureAiSearchClient.KnowledgeBaseFilter(id));
    }

    [Fact]
    public void BuildSearchOptions_UsesTopKAndVectorField()
    {
        var kb = Guid.NewGuid();
        var vector = new[] { 0.25f, 0.5f };
        var options = AzureAiSearchClient.BuildSearchOptions(kb, vector, topK: 3);

        Assert.Equal(3, options.Size);
        Assert.Equal(AzureAiSearchClient.KnowledgeBaseFilter(kb), options.Filter);
        var query = Assert.Single(options.VectorSearch!.Queries);
        var vectorQuery = Assert.IsType<Azure.Search.Documents.Models.VectorizedQuery>(query);
        Assert.Equal(3, vectorQuery.KNearestNeighborsCount);
        Assert.Contains(AzureAiSearchClient.VectorFieldName, vectorQuery.Fields);
        Assert.Contains("content", options.Select);
        Assert.Contains("documentName", options.Select);
        Assert.Contains("id", options.Select);
    }

    [Fact]
    public void CreateIndexDefinition_HasFilterableKnowledgeBaseAndVectorField()
    {
        var index = AzureAiSearchClient.CreateIndexDefinition("waicoach-knowledge", 1536);
        Assert.Equal("waicoach-knowledge", index.Name);
        Assert.Contains(index.Fields, f => f.Name == "id" && f.IsKey == true);
        Assert.Contains(index.Fields, f => f.Name == "knowledgeBaseId" && f.IsFilterable == true);
        Assert.Contains(index.Fields, f => f.Name == "content");
        var vector = Assert.Single(index.Fields, f => f.Name == AzureAiSearchClient.VectorFieldName);
        Assert.Equal(1536, vector.VectorSearchDimensions);
        Assert.Equal(AzureAiSearchClient.VectorProfileName, vector.VectorSearchProfileName);
        Assert.Contains(index.VectorSearch!.Algorithms, a => a is HnswAlgorithmConfiguration);
    }

    [Fact]
    public void ToSearchDocument_PreservesCitationMetadata()
    {
        var record = new KnowledgeChunkRecord
        {
            Id = "doc-0",
            KnowledgeBaseId = Guid.NewGuid(),
            DocumentId = Guid.NewGuid(),
            DocumentName = "pricing.md",
            ChunkIndex = 2,
            Content = "Enterprise is $40.",
            Vector = new[] { 0.1f }
        };

        var document = AzureAiSearchClient.ToSearchDocument(record);
        Assert.Equal("doc-0", document["id"]);
        Assert.Equal("pricing.md", document["documentName"]);
        Assert.Equal(2, document["chunkIndex"]);
        Assert.Equal("Enterprise is $40.", document["content"]);
        Assert.Equal(record.KnowledgeBaseId.ToString(), document["knowledgeBaseId"]);
        Assert.Equal(record.DocumentId.ToString(), document["documentId"]);
    }
}
