using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.Extensions.Options;
using WaiCoach.Api.Entities;
using WaiCoach.Api.Options;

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
        ILogger<ConversationAiService> logger)
    {
        _httpClient = httpClient;
        _options = options.Value;
        _azureOpenAI = azureOpenAI.Value;
        _logger = logger;
    }

    public async Task<string> GenerateCustomerReplyAsync(
        Scenario scenario,
        IReadOnlyList<ConversationMessage> history,
        CancellationToken cancellationToken = default)
    {
        LlmRequestFactory.EnsureConfigured(_azureOpenAI, _options);

        var systemPrompt = BuildConversationSystemPrompt(scenario);
        var messages = BuildChatMessages(systemPrompt, history);

        var payload = LlmRequestFactory.CreateChatPayload(_azureOpenAI, _options, messages);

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

    private static string BuildConversationSystemPrompt(Scenario scenario)
    {
        var baseInstructions =
            """
            You are a fictional customer participating in a professional communication role-play.

            Stay completely in character.
            Do not provide coaching.
            Do not score the employee.
            Do not explain the Golden Rules.
            Respond only as the customer.
            Ask realistic follow-up questions.
            React to the employee's answers.
            Keep replies concise (2-5 sentences) and conversational.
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

    private static List<object> BuildChatMessages(
        string systemPrompt,
        IReadOnlyList<ConversationMessage> history)
    {
        var messages = new List<object>
        {
            new { role = "system", content = systemPrompt }
        };

        foreach (var message in history.OrderBy(m => m.CreatedAt))
        {
            messages.Add(new
            {
                role = message.SenderType.Equals("User", StringComparison.OrdinalIgnoreCase) ? "user" : "assistant",
                content = message.Message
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
