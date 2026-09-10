using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.Options;
using WaiCoach.Api.Options;

namespace WaiCoach.Api.Services.Knowledge;

public sealed class AzureOpenAIEmbeddingService : IEmbeddingService
{
    private readonly HttpClient _httpClient;
    private readonly AzureOpenAIOptions _azure;
    private readonly ILogger<AzureOpenAIEmbeddingService> _logger;

    public AzureOpenAIEmbeddingService(
        HttpClient httpClient,
        IOptions<AzureOpenAIOptions> azure,
        ILogger<AzureOpenAIEmbeddingService> logger)
    {
        _httpClient = httpClient;
        _azure = azure.Value;
        _logger = logger;
    }

    public bool IsConfigured =>
        !string.IsNullOrWhiteSpace(_azure.ApiKey)
        && !string.IsNullOrWhiteSpace(EmbeddingEndpoint)
        && !string.IsNullOrWhiteSpace(_azure.EmbeddingDeployment);

    internal string EmbeddingEndpoint =>
        string.IsNullOrWhiteSpace(_azure.EmbeddingEndpoint) ? _azure.Endpoint : _azure.EmbeddingEndpoint;

    public async Task<float[]> EmbedAsync(string text, CancellationToken cancellationToken = default)
    {
        var vectors = await EmbedManyAsync(new[] { text }, cancellationToken);
        return vectors.Count == 0 ? [] : vectors[0];
    }

    public async Task<IReadOnlyList<float[]>> EmbedManyAsync(
        IReadOnlyList<string> texts,
        CancellationToken cancellationToken = default)
    {
        if (!IsConfigured)
        {
            throw new InvalidOperationException(
                "Azure OpenAI embeddings are not configured. Set AzureOpenAI:ApiKey, AzureOpenAI:Endpoint, and AzureOpenAI:EmbeddingDeployment.");
        }

        if (texts.Count == 0)
        {
            return Array.Empty<float[]>();
        }

        var url = BuildEmbeddingsUrl(_azure);
        var payload = new { input = texts.ToArray() };
        using var request = new HttpRequestMessage(HttpMethod.Post, url);
        request.Headers.TryAddWithoutValidation("api-key", _azure.ApiKey);
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", _azure.ApiKey);
        request.Content = new StringContent(
            JsonSerializer.Serialize(payload),
            Encoding.UTF8,
            "application/json");

        using var response = await _httpClient.SendAsync(request, cancellationToken);
        var body = await response.Content.ReadAsStringAsync(cancellationToken);
        if (!response.IsSuccessStatusCode)
        {
            _logger.LogError(
                "Azure OpenAI embeddings failed. Status={StatusCode} Deployment={Deployment}",
                (int)response.StatusCode,
                _azure.EmbeddingDeployment);
            throw new HttpRequestException(
                $"Azure OpenAI embeddings failed with status {(int)response.StatusCode}. {Truncate(body)}");
        }

        return ParseEmbeddings(body, texts.Count);
    }

    internal static string BuildEmbeddingsUrl(AzureOpenAIOptions azure)
    {
        var endpoint = (string.IsNullOrWhiteSpace(azure.EmbeddingEndpoint) ? azure.Endpoint : azure.EmbeddingEndpoint)
            .TrimEnd('/');
        var resourceRoot = endpoint
            .Replace("/openai/v1", string.Empty, StringComparison.OrdinalIgnoreCase)
            .TrimEnd('/');
        var apiVersion = string.IsNullOrWhiteSpace(azure.ApiVersion) ? "2024-08-01-preview" : azure.ApiVersion;
        return $"{resourceRoot}/openai/deployments/{Uri.EscapeDataString(azure.EmbeddingDeployment)}/embeddings?api-version={apiVersion}";
    }

    internal static IReadOnlyList<float[]> ParseEmbeddings(string body, int expectedCount)
    {
        using var document = JsonDocument.Parse(body);
        if (!document.RootElement.TryGetProperty("data", out var data) || data.ValueKind != JsonValueKind.Array)
        {
            throw new JsonException("Embedding response did not contain a data array.");
        }

        var byIndex = new SortedDictionary<int, float[]>();
        foreach (var item in data.EnumerateArray())
        {
            var index = item.TryGetProperty("index", out var indexEl) ? indexEl.GetInt32() : byIndex.Count;
            if (!item.TryGetProperty("embedding", out var embeddingEl))
            {
                continue;
            }

            var vector = new float[embeddingEl.GetArrayLength()];
            var i = 0;
            foreach (var value in embeddingEl.EnumerateArray())
            {
                vector[i++] = value.GetSingle();
            }

            byIndex[index] = vector;
        }

        if (byIndex.Count == 0)
        {
            throw new JsonException("Embedding response contained no vectors.");
        }

        return byIndex.Values.Take(expectedCount).ToList();
    }

    private static string Truncate(string value, int maxLength = 300)
        => string.IsNullOrEmpty(value) || value.Length <= maxLength
            ? value
            : value[..maxLength] + "...";
}
