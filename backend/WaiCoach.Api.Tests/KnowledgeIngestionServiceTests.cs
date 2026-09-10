using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using WaiCoach.Api.Data;
using WaiCoach.Api.Entities;
using WaiCoach.Api.Options;
using WaiCoach.Api.Services.Knowledge;

namespace WaiCoach.Api.Tests;

public class KnowledgeIngestionServiceTests
{
    [Fact]
    public async Task Ingest_ChunksEmbedsAndUpsertsSearchDocuments()
    {
        var kb = new KnowledgeBase { Id = Guid.NewGuid(), Name = "Acme", CreatedAt = DateTime.UtcNow };
        await using var db = CreateDb(kb);
        var search = new FakeKnowledgeSearchService();
        var embeddings = new FakeEmbeddingService { Vector = new[] { 0.11f, 0.22f } };
        var sut = new KnowledgeIngestionService(
            db,
            search,
            embeddings,
            MsOptions.Create(new RagOptions
            {
                ChunkSizeCharacters = 40,
                ChunkOverlapCharacters = 8
            }),
            NullLogger<KnowledgeIngestionService>.Instance);

        var text = "Acme refunds hardware within 30 days. Enterprise seats cost forty dollars. Shipping takes two business days.";
        await using var stream = new MemoryStream(System.Text.Encoding.UTF8.GetBytes(text));
        var document = await sut.IngestAsync(kb.Id, "policy.txt", "text/plain", stream);

        Assert.Equal("Ready", document.Status);
        Assert.True(document.ChunkCount >= 2);
        Assert.Equal(document.ChunkCount, search.Upserted.Count);
        Assert.All(search.Upserted, chunk =>
        {
            Assert.Equal(kb.Id, chunk.KnowledgeBaseId);
            Assert.Equal(document.Id, chunk.DocumentId);
            Assert.Equal("policy.txt", chunk.DocumentName);
            Assert.Equal(new[] { 0.11f, 0.22f }, chunk.Vector);
            Assert.False(string.IsNullOrWhiteSpace(chunk.Content));
            Assert.False(string.IsNullOrWhiteSpace(chunk.Id));
        });
        Assert.Equal(document.ChunkCount, embeddings.BatchInputs.Count);
    }

    [Fact]
    public async Task Ingest_ThreeCompanyDocuments_StoresEachInSearch()
    {
        var kb = new KnowledgeBase { Id = Guid.NewGuid(), Name = "Acme", CreatedAt = DateTime.UtcNow };
        await using var db = CreateDb(kb);
        var search = new FakeKnowledgeSearchService();
        var sut = new KnowledgeIngestionService(
            db,
            search,
            new FakeEmbeddingService { Vector = new[] { 0.5f } },
            MsOptions.Create(new RagOptions { ChunkSizeCharacters = 800, ChunkOverlapCharacters = 50 }),
            NullLogger<KnowledgeIngestionService>.Instance);

        var documents = new Dictionary<string, string>
        {
            ["refund-policy.txt"] = "Acme accepts returns of unopened hardware within 30 days of delivery.",
            ["pricing.txt"] = "Enterprise seats cost $40 per user per month and include SSO.",
            ["shipping.txt"] = "Standard shipping takes 2 business days inside the continental US."
        };
        foreach (var (name, text) in documents)
        {
            await using var stream = new MemoryStream(System.Text.Encoding.UTF8.GetBytes(text));
            var document = await sut.IngestAsync(kb.Id, name, "text/plain", stream);
            Assert.Equal("Ready", document.Status);
            Assert.True(document.ChunkCount >= 1);
        }

        Assert.Equal(3, db.KnowledgeDocuments.Count());
        Assert.Equal(3, search.Upserted.Select(c => c.DocumentId).Distinct().Count());
    }

    [Fact]
    public async Task Ingest_MissingSearchConfig_ThrowsWithoutWritingReadyDocument()
    {
        var kb = new KnowledgeBase { Id = Guid.NewGuid(), Name = "Acme", CreatedAt = DateTime.UtcNow };
        await using var db = CreateDb(kb);
        var search = new FakeKnowledgeSearchService { Configured = false };
        var sut = new KnowledgeIngestionService(
            db,
            search,
            new FakeEmbeddingService(),
            MsOptions.Create(new RagOptions()),
            NullLogger<KnowledgeIngestionService>.Instance);

        await using var stream = new MemoryStream(System.Text.Encoding.UTF8.GetBytes("hello"));
        await Assert.ThrowsAsync<KnowledgeIngestionException>(
            () => sut.IngestAsync(kb.Id, "policy.txt", "text/plain", stream));
        Assert.Empty(db.KnowledgeDocuments);
    }

    private static WaiCoachDbContext CreateDb(KnowledgeBase knowledgeBase)
    {
        var options = new DbContextOptionsBuilder<WaiCoachDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .Options;
        var db = new WaiCoachDbContext(options);
        db.KnowledgeBases.Add(knowledgeBase);
        db.SaveChanges();
        return db;
    }
}
