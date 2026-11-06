using System.Net;
using System.Text;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using WaiCoach.Api.Entities;
using WaiCoach.Api.Options;
using WaiCoach.Api.Services;
using WaiCoach.Api.Services.Knowledge;

namespace WaiCoach.Api.Tests;

public class ConversationAiServiceRagTests
{
    [Fact]
    public async Task RagDisabled_DoesNotRetrieve_AndKeepsExistingPrompt()
    {
        var retrieval = new FakeKnowledgeRetrievalService
        {
            Hits =
            {
                new KnowledgeSearchHit { Content = "SECRET_FACT", DocumentName = "x.txt", ChunkId = "1" }
            }
        };
        var capture = new CaptureHandler();
        var sut = CreateSut(capture, new RagOptions { Enabled = false }, retrieval);
        var scenario = SampleScenario(knowledgeBaseId: Guid.NewGuid());

        var reply = await sut.GenerateCustomerReplyAsync(scenario, UserHistory("What is pricing?"));

        Assert.Equal("Thanks, that helps.", reply);
        Assert.Equal(0, retrieval.CallCount);
        Assert.DoesNotContain(KnowledgePromptBuilder.CompanyFactsMarker, capture.Body);
        Assert.Contains("Stay completely in character", capture.Body);
        Assert.Contains("What is pricing?", capture.Body);
    }

    [Fact]
    public async Task ScenarioWithoutKnowledgeBase_DoesNotRetrieve()
    {
        var retrieval = new FakeKnowledgeRetrievalService();
        var capture = new CaptureHandler();
        var sut = CreateSut(capture, new RagOptions { Enabled = true, TopK = 4 }, retrieval);

        await sut.GenerateCustomerReplyAsync(SampleScenario(knowledgeBaseId: null), UserHistory("Hello"));

        Assert.Equal(0, retrieval.CallCount);
        Assert.DoesNotContain(KnowledgePromptBuilder.CompanyFactsMarker, capture.Body);
    }

    [Fact]
    public async Task RetrievedContext_IsAddedToSystemMessage()
    {
        var kb = Guid.NewGuid();
        var retrieval = new FakeKnowledgeRetrievalService
        {
            Hits =
            {
                new KnowledgeSearchHit
                {
                    ChunkId = "chunk-1",
                    KnowledgeBaseId = kb,
                    DocumentId = Guid.NewGuid(),
                    DocumentName = "pricing.md",
                    ChunkIndex = 0,
                    Content = "Enterprise seats cost $40 per month."
                }
            }
        };
        var capture = new CaptureHandler();
        var sut = CreateSut(capture, new RagOptions { Enabled = true, TopK = 4 }, retrieval);

        var reply = await sut.GenerateCustomerReplyAsync(SampleScenario(kb), UserHistory("How much is enterprise?"));

        Assert.Equal("Thanks, that helps.", reply);
        Assert.Equal(1, retrieval.CallCount);
        Assert.Equal(kb, retrieval.LastKnowledgeBaseId);
        Assert.Equal("How much is enterprise?", retrieval.LastQuery);
        Assert.Contains(KnowledgePromptBuilder.CompanyFactsMarker, capture.Body);
        Assert.Contains("Enterprise seats cost $40 per month.", capture.Body);
        Assert.Contains("pricing.md #0 id=chunk-1", capture.Body);
        Assert.Contains("How much is enterprise?", capture.Body);
        Assert.Contains("Stay completely in character", capture.Body);
    }

    [Fact]
    public async Task NoRelevantDocuments_StillRespondsWithoutKnowledgeBlock()
    {
        var retrieval = new FakeKnowledgeRetrievalService();
        var capture = new CaptureHandler();
        var sut = CreateSut(capture, new RagOptions { Enabled = true }, retrieval);

        var reply = await sut.GenerateCustomerReplyAsync(
            SampleScenario(Guid.NewGuid()),
            UserHistory("Tell me a joke"));

        Assert.Equal("Thanks, that helps.", reply);
        Assert.Equal(1, retrieval.CallCount);
        Assert.DoesNotContain(KnowledgePromptBuilder.CompanyFactsMarker, capture.Body);
    }

    [Fact]
    public async Task OpeningGreeting_SkipsRetrieval()
    {
        var retrieval = new FakeKnowledgeRetrievalService();
        var capture = new CaptureHandler();
        var sut = CreateSut(capture, new RagOptions { Enabled = true }, retrieval);

        await sut.GenerateCustomerReplyAsync(SampleScenario(Guid.NewGuid()), Array.Empty<ConversationMessage>());

        Assert.Equal(0, retrieval.CallCount);
        Assert.Contains("Please greet me", capture.Body);
    }

    [Fact]
    public async Task SpokenTurn_AsksForShortReplies_AndCapsTokens()
    {
        var capture = new CaptureHandler();
        var sut = CreateSut(capture, new RagOptions { Enabled = false }, new FakeKnowledgeRetrievalService());

        await sut.GenerateCustomerReplyAsync(
            SampleScenario(knowledgeBaseId: null),
            UserHistory("Hello"),
            spokenTurn: true);

        Assert.Contains("one short spoken sentence", capture.Body);
        Assert.Contains("live phone call", capture.Body);
        Assert.Contains("\"max_tokens\":120", capture.Body.Replace(" ", string.Empty));
        Assert.DoesNotContain("2-5 sentences", capture.Body);
    }

    [Fact]
    public async Task LongHistory_SendsOnlyRecentTurns_AndKeepsTheLatestUtterance()
    {
        var capture = new CaptureHandler();
        var sut = CreateSut(capture, new RagOptions { Enabled = false }, new FakeKnowledgeRetrievalService());
        var history = new List<ConversationMessage>();
        var start = DateTime.UtcNow;
        for (var i = 0; i < ConversationAiService.RecentHistoryMessageLimit + 5; i++)
        {
            history.Add(new ConversationMessage
            {
                Id = Guid.NewGuid(),
                SenderType = i % 2 == 0 ? "User" : "AI",
                Message = $"turn-{i}",
                CreatedAt = start.AddSeconds(i)
            });
        }

        await sut.GenerateCustomerReplyAsync(SampleScenario(null), history);

        Assert.DoesNotContain("turn-0", capture.Body);
        Assert.Contains($"turn-{history.Count - 1}", capture.Body);
        Assert.Contains("Stay completely in character", capture.Body);
    }

    private static ConversationAiService CreateSut(
        CaptureHandler handler,
        RagOptions rag,
        IKnowledgeRetrievalService retrieval)
    {
        return new ConversationAiService(
            new HttpClient(handler),
            MsOptions.Create(new OpenRouterOptions
            {
                ApiKey = "test-openrouter",
                Model = "openrouter/free",
                BaseUrl = "https://openrouter.ai/api/v1",
                MaxTokens = 256
            }),
            MsOptions.Create(new AzureOpenAIOptions()),
            MsOptions.Create(rag),
            retrieval,
            NullLogger<ConversationAiService>.Instance);
    }

    private static Scenario SampleScenario(Guid? knowledgeBaseId) => new()
    {
        Id = Guid.NewGuid(),
        Name = "Kickoff",
        Objective = "Build trust",
        Difficulty = "Green",
        PersonaName = "John Smith",
        PersonaRole = "VP",
        PersonaDescription = "Patient",
        SystemPrompt = "Keep replies short.",
        KnowledgeBaseId = knowledgeBaseId
    };

    private static List<ConversationMessage> UserHistory(string text) =>
    [
        new()
        {
            Id = Guid.NewGuid(),
            SenderType = "User",
            Message = text,
            CreatedAt = DateTime.UtcNow
        }
    ];
}

internal sealed class CaptureHandler : HttpMessageHandler
{
    public string Body { get; private set; } = string.Empty;

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        Body = request.Content is null ? string.Empty : await request.Content.ReadAsStringAsync(cancellationToken);
        var json = """{"choices":[{"message":{"content":"Thanks, that helps."}}]}""";
        return new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StringContent(json, Encoding.UTF8, "application/json")
        };
    }
}
