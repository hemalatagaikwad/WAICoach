using System.Net;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.Extensions.Options;
using WaiCoach.Api.Entities;
using WaiCoach.Api.Options;
using WaiCoach.Api.Services.Knowledge;

namespace WaiCoach.Api.Services;

/// <summary>
/// Calls OpenRouter to generate in-character customer replies only.
/// Does not evaluate, coach, or score the employee.
/// </summary>
public class ConversationAiService : IConversationAiService
{
    private readonly HttpClient _httpClient;
    private readonly OpenRouterOptions _options;
    private readonly AzureOpenAIOptions _azureOpenAI;
    private readonly RagOptions _rag;
    private readonly IKnowledgeRetrievalService _knowledgeRetrieval;
    private readonly ILogger<ConversationAiService> _logger;

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull
    };

    public ConversationAiService(
        HttpClient httpClient,
        IOptions<OpenRouterOptions> options,
        IOptions<AzureOpenAIOptions> azureOpenAI,
        IOptions<RagOptions> rag,
        IKnowledgeRetrievalService knowledgeRetrieval,
        ILogger<ConversationAiService> logger)
    {
        _httpClient = httpClient;
        _options = options.Value;
        _azureOpenAI = azureOpenAI.Value;
        _rag = rag.Value;
        _knowledgeRetrieval = knowledgeRetrieval;
        _logger = logger;
    }

    public async Task<string> GenerateCustomerReplyAsync(
        Scenario scenario,
        IReadOnlyList<ConversationMessage> history,
        CancellationToken cancellationToken = default,
        bool spokenTurn = false)
    {
        LlmRequestFactory.EnsureConfigured(_azureOpenAI, _options);

        var knowledgeHits = await TryRetrieveCompanyKnowledgeAsync(scenario, history, cancellationToken);
        var systemPrompt = KnowledgePromptBuilder.AppendCompanyFacts(
            BuildConversationSystemPrompt(scenario, spokenTurn),
            knowledgeHits);
        var messages = BuildChatMessages(systemPrompt, history, spokenTurn);

        var payload = LlmRequestFactory.CreateChatPayload(
            _azureOpenAI,
            _options,
            messages,
            spokenTurn ? SpokenMaxTokens(_azureOpenAI) : null,
            spokenTurn ? SpokenReasoningEffort(_azureOpenAI) : null);

        try
        {
            using var request = LlmRequestFactory.Create(payload, _azureOpenAI, _options);
            using var response = await _httpClient.SendAsync(request, cancellationToken);
            var body = await response.Content.ReadAsStringAsync(cancellationToken);

            if (!response.IsSuccessStatusCode)
            {
                _logger.LogError(
                    "OpenRouter conversation API failed. Status={StatusCode} Body={Body}",
                    (int)response.StatusCode,
                    Truncate(body));

                throw new ClaudeApiException(
                    $"Azure OpenAI / LLM request failed with status {(int)response.StatusCode}. {Truncate(body, 300)}",
                    (int)response.StatusCode);
            }

            var text = ExtractAssistantText(body);
            if (string.IsNullOrWhiteSpace(text))
            {
                throw new ClaudeApiException("OpenRouter returned an empty conversation response.");
            }

            return text.Trim();
        }
        catch (ClaudeApiException)
        {
            throw;
        }
        catch (TaskCanceledException ex) when (!cancellationToken.IsCancellationRequested)
        {
            _logger.LogError(ex, "OpenRouter conversation request timed out.");
            throw new ClaudeApiException("OpenRouter conversation request timed out.", (int)HttpStatusCode.GatewayTimeout, ex);
        }
        catch (HttpRequestException ex)
        {
            _logger.LogError(ex, "OpenRouter conversation HTTP request failed.");
            throw new ClaudeApiException("Unable to reach OpenRouter API for conversation.", null, ex);
        }
        catch (JsonException ex)
        {
            _logger.LogError(ex, "Failed to parse OpenRouter conversation response.");
            throw new ClaudeApiException("OpenRouter conversation response was not valid JSON.", null, ex);
        }
    }

    /// <summary>
    /// GPT-5 spends completion budget on hidden reasoning. A live reply uses low effort and enough
    /// room for that pass plus one spoken sentence. Other models stay on a small token cap.
    /// </summary>
    private static int SpokenMaxTokens(AzureOpenAIOptions azure)
        => IsGpt5(azure) ? 250 : 80;

    private static string? SpokenReasoningEffort(AzureOpenAIOptions azure)
        => IsGpt5(azure) ? "minimal" : null;

    private static bool IsGpt5(AzureOpenAIOptions azure)
        => LlmRequestFactory.IsAzureConfigured(azure)
            && azure.Model.Contains("gpt-5", StringComparison.OrdinalIgnoreCase);

    private static string BuildConversationSystemPrompt(Scenario scenario, bool spokenTurn = false)
    {
        var lengthRule = spokenTurn
            ? "Speak as if you are on a live phone call. Say one short sentence only, then stop. Ask at most one new question. Never ask a question you already asked. After the learner answers, move to a different question. Do not repeat the learner's words. Do not list items."
            : "Keep replies concise (2-5 sentences) and conversational.";
        var baseInstructions =
            $"""
            You are a fictional customer participating in a professional communication role-play.

            Stay completely in character.
            Do not provide coaching.
            Do not score the employee.
            Do not explain the Golden Rules.
            Respond only as the customer.
            Ask realistic follow-up questions.
            React to the employee's answers.
            {lengthRule}
            """;

        var difficulty = string.IsNullOrWhiteSpace(scenario.Difficulty) ? "Green" : scenario.Difficulty;
        var difficultyGuidance = difficulty.Equals("Green", StringComparison.OrdinalIgnoreCase)
            ? "The difficulty is Green, so remain supportive and patient."
            : difficulty.Equals("Red", StringComparison.OrdinalIgnoreCase)
                ? "The difficulty is Red, so be challenging, skeptical, and press for specifics."
                : "The difficulty is Amber, so be reasonably demanding but fair.";

        return
            $"{baseInstructions.Trim()}\n{difficultyGuidance}\n\n" +
            $"Your identity:\n" +
            $"- Name: {scenario.PersonaName}\n" +
            $"- Role: {scenario.PersonaRole}\n" +
            $"- Personality: {scenario.PersonaDescription}\n\n" +
            $"Scenario: {scenario.Name}\n" +
            $"Objective for the employee (do not reveal coaching criteria): {scenario.Objective}\n\n" +
            (string.IsNullOrWhiteSpace(scenario.SystemPrompt)
                ? string.Empty
                : $"Additional scenario guidance:\n{scenario.SystemPrompt}");
    }

    internal static string LastUserUtterance(IReadOnlyList<ConversationMessage> history)
    {
        for (var i = history.Count - 1; i >= 0; i--)
        {
            if (history[i].SenderType.Equals("User", StringComparison.OrdinalIgnoreCase)
                && !string.IsNullOrWhiteSpace(history[i].Message))
            {
                return history[i].Message.Trim();
            }
        }

        return string.Empty;
    }

    private async Task<IReadOnlyList<KnowledgeSearchHit>> TryRetrieveCompanyKnowledgeAsync(
        Scenario scenario,
        IReadOnlyList<ConversationMessage> history,
        CancellationToken cancellationToken)
    {
        if (!_rag.Enabled || scenario.KnowledgeBaseId is not Guid knowledgeBaseId || knowledgeBaseId == Guid.Empty)
        {
            return Array.Empty<KnowledgeSearchHit>();
        }

        var query = LastUserUtterance(history);
        if (string.IsNullOrWhiteSpace(query))
        {
            return Array.Empty<KnowledgeSearchHit>();
        }

        try
        {
            return await _knowledgeRetrieval.RetrieveForConversationAsync(
                knowledgeBaseId,
                query,
                cancellationToken);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(
                ex,
                "Company knowledge retrieval failed; continuing without RAG. ScenarioId={ScenarioId}",
                scenario.Id);
            return Array.Empty<KnowledgeSearchHit>();
        }
    }

    /// <summary>
    /// A long spoken answer makes GPT-5 slow and encourages it to echo the learner.
    /// The full text stays in the database; only a short recent slice is sent for a live reply.
    /// </summary>
    internal static string TrimSpokenUtterance(string text)
    {
        const int max = 220;
        var trimmed = text.Trim();
        if (trimmed.Length <= max)
        {
            return trimmed;
        }

        return trimmed[..150].TrimEnd() + " ... " + trimmed[^50..].TrimStart();
    }

    private static List<object> BuildChatMessages(
        string systemPrompt,
        IReadOnlyList<ConversationMessage> history,
        bool spokenTurn)
    {
        var messages = new List<object>
        {
            new { role = "system", content = systemPrompt }
        };

        IEnumerable<ConversationMessage> source = history.OrderBy(m => m.CreatedAt);
        if (spokenTurn)
        {
            source = source.TakeLast(16);
        }

        foreach (var message in source)
        {
            var isUser = message.SenderType.Equals("User", StringComparison.OrdinalIgnoreCase);
            messages.Add(new
            {
                role = isUser ? "user" : "assistant",
                content = spokenTurn && isUser ? TrimSpokenUtterance(message.Message) : message.Message
            });
        }

        if (history.Count == 0)
        {
            messages.Add(new
            {
                role = "user",
                content = "Please greet me and open the conversation as the customer."
            });
        }

        return messages;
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

    private static string Truncate(string value, int maxLength = 500)
        => string.IsNullOrEmpty(value) || value.Length <= maxLength
            ? value
            : value[..maxLength] + "...";
}
