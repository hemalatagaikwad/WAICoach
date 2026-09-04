using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.Extensions.Options;
using WaiCoach.Api.DTOs;
using WaiCoach.Api.Entities;
using WaiCoach.Api.Options;

namespace WaiCoach.Api.Services;

/// <summary>
/// Calls OpenRouter with a separate evaluation prompt to score a completed practice session.
/// Does not participate in the live customer conversation.
/// </summary>
public class FeedbackAiService : IFeedbackAiService
{
    private readonly HttpClient _httpClient;
    private readonly OpenRouterOptions _options;
    private readonly AzureOpenAIOptions _azureOpenAI;
    private readonly ILogger<FeedbackAiService> _logger;

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull
    };

    private const string FeedbackSystemPrompt =
        """
        You are an evaluator for a professional communication role-play coaching application.
        You are NOT the customer.
        Analyze the transcript and return ONLY valid JSON.
        Do not include markdown fences or commentary outside JSON.
        """;

    public FeedbackAiService(
        HttpClient httpClient,
        IOptions<OpenRouterOptions> options,
        IOptions<AzureOpenAIOptions> azureOpenAI,
        ILogger<FeedbackAiService> logger)
    {
        _httpClient = httpClient;
        _options = options.Value;
        _azureOpenAI = azureOpenAI.Value;
        _logger = logger;
    }

    public async Task<ClaudeFeedbackResponse> EvaluateSessionAsync(
        Scenario scenario,
        IReadOnlyList<ConversationMessage> transcript,
        CancellationToken cancellationToken = default)
    {
        LlmRequestFactory.EnsureConfigured(_azureOpenAI, _options);

        var evaluationUserPrompt = BuildEvaluationUserPrompt(scenario, transcript);

        var payload = LlmRequestFactory.CreateChatPayload(
            _azureOpenAI,
            _options,
            new[]
            {
                new { role = "system", content = FeedbackSystemPrompt.Trim() },
                new { role = "user", content = evaluationUserPrompt }
            },
            Math.Max(LlmRequestFactory.MaxTokens(_azureOpenAI, _options), 1500));

        try
        {
            using var request = LlmRequestFactory.Create(payload, _azureOpenAI, _options);
            using var response = await _httpClient.SendAsync(request, cancellationToken);
            var body = await response.Content.ReadAsStringAsync(cancellationToken);

            if (!response.IsSuccessStatusCode)
            {
                _logger.LogError(
                    "OpenRouter feedback API failed. Status={StatusCode} Body={Body}",
                    (int)response.StatusCode,
                    Truncate(body));

                throw new ClaudeApiException(
                    $"OpenRouter feedback request failed with status {(int)response.StatusCode}.",
                    (int)response.StatusCode);
            }

            var text = ExtractAssistantText(body);
            if (string.IsNullOrWhiteSpace(text))
            {
                throw new ClaudeApiException("OpenRouter returned an empty feedback response.");
            }

            var json = ExtractJson(text);
            var result = JsonSerializer.Deserialize<ClaudeFeedbackResponse>(json, JsonOptions)
                         ?? throw new ClaudeApiException("Unable to parse OpenRouter feedback JSON.");

            Normalize(result);
            return result;
        }
        catch (ClaudeApiException)
        {
            throw;
        }
        catch (TaskCanceledException ex) when (!cancellationToken.IsCancellationRequested)
        {
            _logger.LogError(ex, "OpenRouter feedback request timed out.");
            throw new ClaudeApiException("OpenRouter feedback request timed out.", (int)HttpStatusCode.GatewayTimeout, ex);
        }
        catch (HttpRequestException ex)
        {
            _logger.LogError(ex, "OpenRouter feedback HTTP request failed.");
            throw new ClaudeApiException("Unable to reach OpenRouter API for feedback.", null, ex);
        }
        catch (JsonException ex)
        {
            _logger.LogError(ex, "Failed to parse OpenRouter feedback response.");
            throw new ClaudeApiException("OpenRouter feedback response was not valid JSON.", null, ex);
        }
    }

    private static string BuildEvaluationUserPrompt(
        Scenario scenario,
        IReadOnlyList<ConversationMessage> transcript)
    {
        var goldenRules = JsonSerializer.Deserialize<List<string>>(scenario.GoldenRules) ?? new List<string>();
        var goldenRulesText = string.Join(
            Environment.NewLine,
            goldenRules.Select((r, i) => $"{i + 1}. {r}"));

        var transcriptText = string.Join(
            Environment.NewLine,
            transcript
                .OrderBy(m => m.CreatedAt)
                .Select(m => $"{m.SenderType}: {m.Message}"));

        return
            "Evaluate the Project Manager employee's performance in this conversation with the customer persona.\n\n" +
            $"Scenario: {scenario.Name}\n" +
            $"Objective: {scenario.Objective}\n" +
            $"Difficulty: {scenario.Difficulty}\n" +
            $"Customer persona: {scenario.PersonaName}, {scenario.PersonaRole}\n" +
            "Golden Rules:\n" +
            $"{goldenRulesText}\n\n" +
            "Transcript:\n" +
            $"{transcriptText}\n\n" +
            "Return ONLY valid JSON with this exact shape:\n" +
            "{\n" +
            "  \"overallScore\": 0,\n" +
            "  \"customerSentiment\": \"Positive\",\n" +
            "  \"strengths\": [],\n" +
            "  \"improvements\": [],\n" +
            "  \"goldenRules\": [\n" +
            "    {\n" +
            "      \"rule\": \"\",\n" +
            "      \"result\": \"Met\",\n" +
            "      \"comment\": \"\"\n" +
            "    }\n" +
            "  ]\n" +
            "}\n\n" +
            "Rules:\n" +
            "- overallScore must be an integer from 0 to 10.\n" +
            "- customerSentiment must be one of: Positive, Neutral, Negative.\n" +
            "- strengths and improvements must be arrays of short strings.\n" +
            "- goldenRules must include one object for each Golden Rule.\n" +
            "- result must be one of: Met, Partially Met, Not Met.";
    }

    private static void Normalize(ClaudeFeedbackResponse result)
    {
        result.OverallScore = Math.Clamp(result.OverallScore, 0, 10);
        result.Strengths ??= new List<string>();
        result.Improvements ??= new List<string>();
        result.GoldenRules ??= new List<GoldenRuleResultDto>();

        if (string.IsNullOrWhiteSpace(result.CustomerSentiment))
        {
            result.CustomerSentiment = "Neutral";
        }
    }

    private static string? ExtractAssistantText(string body)
    {
        using var document = JsonDocument.Parse(body);
        return document.RootElement
            .GetProperty("choices")[0]
            .GetProperty("message")
            .GetProperty("content")
            .GetString();
    }

    private static string ExtractJson(string text)
    {
        var trimmed = text.Trim();
        if (trimmed.StartsWith("```", StringComparison.Ordinal))
        {
            var firstNewLine = trimmed.IndexOf('\n');
            var lastFence = trimmed.LastIndexOf("```", StringComparison.Ordinal);
            if (firstNewLine >= 0 && lastFence > firstNewLine)
            {
                trimmed = trimmed[(firstNewLine + 1)..lastFence].Trim();
            }
        }

        var start = trimmed.IndexOf('{');
        var end = trimmed.LastIndexOf('}');
        if (start >= 0 && end > start)
        {
            return trimmed[start..(end + 1)];
        }

        return trimmed;
    }

    private static string Truncate(string value, int maxLength = 500)
        => string.IsNullOrEmpty(value) || value.Length <= maxLength
            ? value
            : value[..maxLength] + "...";
}
