using System.Net;
using System.Text;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using WaiCoach.Api.Options;
using WaiCoach.Api.Services.Knowledge;

namespace WaiCoach.Api.Tests;

public class AzureOpenAIEmbeddingServiceTests
{
    [Fact]
    public async Task EmbedAsync_PostsToConfiguredDeployment()
    {
        HttpRequestMessage? captured = null;
        string? capturedBody = null;
        var handler = new StubHandler(async request =>
        {
            captured = request;
            capturedBody = await request.Content!.ReadAsStringAsync();
            var json = """{"data":[{"index":0,"embedding":[0.1,0.2,0.3]}]}""";
            return new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(json, Encoding.UTF8, "application/json")
            };
        });

        var options = MsOptions.Create(new AzureOpenAIOptions
        {
            ApiKey = "test-key",
            Endpoint = "https://example.openai.azure.com",
            EmbeddingDeployment = "text-embedding-3-small",
            ApiVersion = "2024-08-01-preview"
        });
        var sut = new AzureOpenAIEmbeddingService(new HttpClient(handler), options, NullLogger<AzureOpenAIEmbeddingService>.Instance);

        var vector = await sut.EmbedAsync("What is the refund window?");

        Assert.Equal(new[] { 0.1f, 0.2f, 0.3f }, vector);
        Assert.NotNull(captured);
        Assert.Equal(HttpMethod.Post, captured!.Method);
        Assert.Contains("/openai/deployments/text-embedding-3-small/embeddings", captured.RequestUri!.ToString());
        Assert.Contains("api-version=2024-08-01-preview", captured.RequestUri.ToString());
        Assert.Contains("What is the refund window?", capturedBody);
        Assert.True(captured.Headers.TryGetValues("api-key", out var apiKeys));
        Assert.Equal("test-key", Assert.Single(apiKeys));
    }

    [Fact]
    public void BuildEmbeddingsUrl_UsesEmbeddingEndpointOverride()
    {
        var url = AzureOpenAIEmbeddingService.BuildEmbeddingsUrl(new AzureOpenAIOptions
        {
            Endpoint = "https://chat.openai.azure.com",
            EmbeddingEndpoint = "https://embed.openai.azure.com",
            EmbeddingDeployment = "embed-deploy",
            ApiVersion = "2024-08-01-preview"
        });

        Assert.StartsWith("https://embed.openai.azure.com/openai/deployments/embed-deploy/embeddings", url);
    }

    [Fact]
    public void ParseEmbeddings_OrdersByIndex()
    {
        var body = """{"data":[{"index":1,"embedding":[2]},{"index":0,"embedding":[1]}]}""";
        var vectors = AzureOpenAIEmbeddingService.ParseEmbeddings(body, 2);
        Assert.Equal(1f, vectors[0][0]);
        Assert.Equal(2f, vectors[1][0]);
    }
}

internal sealed class StubHandler : HttpMessageHandler
{
    private readonly Func<HttpRequestMessage, Task<HttpResponseMessage>> _handler;

    public StubHandler(Func<HttpRequestMessage, Task<HttpResponseMessage>> handler)
    {
        _handler = handler;
    }

    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        => _handler(request);
}
