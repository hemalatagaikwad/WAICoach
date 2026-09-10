using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using WaiCoach.Api.Options;
using WaiCoach.Api.Services.Knowledge;

namespace WaiCoach.Api.Tests;

public class KnowledgeRetrievalServiceTests
{
    [Fact]
    public async Task Retrieve_EmbedsQuery_ThenVectorSearchWithTopK()
    {
        var kb = Guid.NewGuid();
        var embeddings = new FakeEmbeddingService { Vector = new[] { 0.4f, 0.6f } };
        var search = new FakeKnowledgeSearchService
        {
            Hits =
            {
                new KnowledgeSearchHit
                {
                    ChunkId = "c1",
                    KnowledgeBaseId = kb,
                    DocumentId = Guid.NewGuid(),
                    DocumentName = "policy.txt",
                    ChunkIndex = 0,
                    Content = "Refunds are accepted within 30 days.",
                    Score = 0.9
                }
            }
        };
        var sut = new KnowledgeRetrievalService(
            search,
            embeddings,
            MsOptions.Create(new RagOptions { Enabled = true, TopK = 5, MaxContextCharacters = 3000 }),
            NullLogger<KnowledgeRetrievalService>.Instance);

        var hits = await sut.RetrieveForConversationAsync(kb, "What is the refund policy?");

        Assert.Equal("What is the refund policy?", embeddings.LastInput);
        Assert.Equal(kb, search.LastKnowledgeBaseId);
        Assert.Equal(new[] { 0.4f, 0.6f }, search.LastVector);
        Assert.Equal(5, search.LastTopK);
        var hit = Assert.Single(hits);
        Assert.Equal("policy.txt", hit.DocumentName);
        Assert.Equal("c1", hit.ChunkId);
        Assert.Contains("30 days", hit.Content);
    }

    [Fact]
    public async Task Retrieve_HonorsTopK()
    {
        var search = new FakeKnowledgeSearchService
        {
            Hits =
            {
                new KnowledgeSearchHit { Content = "one", ChunkId = "1" },
                new KnowledgeSearchHit { Content = "two", ChunkId = "2" },
                new KnowledgeSearchHit { Content = "three", ChunkId = "3" }
            }
        };
        var sut = new KnowledgeRetrievalService(
            search,
            new FakeEmbeddingService { Vector = new[] { 1f } },
            MsOptions.Create(new RagOptions { TopK = 2, MaxContextCharacters = 3000 }),
            NullLogger<KnowledgeRetrievalService>.Instance);

        var hits = await sut.RetrieveForConversationAsync(Guid.NewGuid(), "policy");

        Assert.Equal(2, search.LastTopK);
        Assert.Equal(2, hits.Count);
        Assert.Equal(new[] { "1", "2" }, hits.Select(h => h.ChunkId).ToArray());
    }

    [Fact]
    public async Task Retrieve_NoHits_ReturnsEmpty()
    {
        var sut = new KnowledgeRetrievalService(
            new FakeKnowledgeSearchService(),
            new FakeEmbeddingService { Vector = new[] { 1f } },
            MsOptions.Create(new RagOptions { Enabled = true, TopK = 4, MaxContextCharacters = 3000 }),
            NullLogger<KnowledgeRetrievalService>.Instance);

        var hits = await sut.RetrieveForConversationAsync(Guid.NewGuid(), "Anything about shipping?");
        Assert.Empty(hits);
    }

    [Fact]
    public void CapContext_RespectsMaxCharacters()
    {
        var hits = new[]
        {
            new KnowledgeSearchHit { Content = new string('a', 80), DocumentName = "a.txt", ChunkId = "1" },
            new KnowledgeSearchHit { Content = new string('b', 80), DocumentName = "b.txt", ChunkId = "2" }
        };

        var capped = KnowledgeRetrievalService.CapContext(hits, maxContextCharacters: 100);
        Assert.Equal(2, capped.Count);
        Assert.Equal(80, capped[0].Content.Length);
        Assert.True(capped[1].Content.Length <= 21);
        Assert.EndsWith("…", capped[1].Content);
    }
}

public class KnowledgePromptBuilderTests
{
    [Fact]
    public void AppendCompanyFacts_LeavesPromptUnchangedWhenEmpty()
    {
        var prompt = "Stay in character.";
        Assert.Equal(prompt, KnowledgePromptBuilder.AppendCompanyFacts(prompt, Array.Empty<KnowledgeSearchHit>()));
    }

    [Fact]
    public void AppendCompanyFacts_InjectsCustomerCompanyFactsMode()
    {
        var prompt = KnowledgePromptBuilder.AppendCompanyFacts(
            "Stay in character.",
            new[]
            {
                new KnowledgeSearchHit
                {
                    ChunkId = "chunk-9",
                    DocumentName = "pricing.md",
                    ChunkIndex = 1,
                    Content = "Enterprise seats cost $40."
                }
            });

        Assert.Contains(KnowledgePromptBuilder.CompanyFactsMarker, prompt);
        Assert.Contains("pricing.md #1 id=chunk-9", prompt);
        Assert.Contains("Enterprise seats cost $40.", prompt);
        Assert.Contains("Do not coach the employee", prompt);
    }
}
