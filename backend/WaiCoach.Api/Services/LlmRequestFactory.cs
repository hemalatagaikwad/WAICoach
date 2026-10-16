using System.Net.Http.Headers;
using WaiCoach.Api.Options;

namespace WaiCoach.Api.Services;

internal static class LlmRequestFactory
{
    public static bool IsAzureConfigured(AzureOpenAIOptions azure)
        => !string.IsNullOrWhiteSpace(azure.ApiKey) && !string.IsNullOrWhiteSpace(azure.Endpoint);

    public static void EnsureConfigured(AzureOpenAIOptions azure, OpenRouterOptions openRouter)
    {
        if (IsAzureConfigured(azure) || !string.IsNullOrWhiteSpace(openRouter.ApiKey))
        {
            return;
        }

        throw new ClaudeApiException(
            "No LLM is configured. Set AzureOpenAI:ApiKey and AzureOpenAI:Endpoint, or OpenRouter:ApiKey.");
    }

    public static string Model(AzureOpenAIOptions azure, OpenRouterOptions openRouter)
        => IsAzureConfigured(azure) ? azure.Model : openRouter.Model;

    public static int MaxTokens(AzureOpenAIOptions azure, OpenRouterOptions openRouter)
        => IsAzureConfigured(azure) ? azure.MaxTokens : openRouter.MaxTokens;

    /// <summary>
    /// GPT-5 family on Azure rejects max_tokens; use max_completion_tokens instead.
    /// </summary>
    public static object CreateChatPayload(
        AzureOpenAIOptions azure,
        OpenRouterOptions openRouter,
        object messages,
        int? maxTokensOverride = null,
        string? reasoningEffort = null)
    {
        var model = Model(azure, openRouter);
        var maxTokens = maxTokensOverride ?? MaxTokens(azure, openRouter);

        if (IsAzureConfigured(azure))
        {
            if (!string.IsNullOrWhiteSpace(reasoningEffort)
                && model.Contains("gpt-5", StringComparison.OrdinalIgnoreCase))
            {
                return new
                {
                    model,
                    max_completion_tokens = maxTokens,
                    reasoning_effort = reasoningEffort,
                    messages
                };
            }

            return new
            {
                model,
                max_completion_tokens = maxTokens,
                messages
            };
        }

        return new
        {
            model,
            max_tokens = maxTokens,
            messages
        };
    }

    public static HttpRequestMessage Create(
        object payload,
        AzureOpenAIOptions azure,
        OpenRouterOptions openRouter)
    {
        if (IsAzureConfigured(azure))
        {
            var url = BuildAzureChatCompletionsUrl(azure);
            var request = new HttpRequestMessage(HttpMethod.Post, url);
            request.Headers.TryAddWithoutValidation("api-key", azure.ApiKey);
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", azure.ApiKey);
            request.Content = JsonContent(payload);
            return request;
        }

        var endpoint = $"{openRouter.BaseUrl.TrimEnd('/')}/chat/completions";
        var openRouterRequest = new HttpRequestMessage(HttpMethod.Post, endpoint);
        openRouterRequest.Headers.Authorization = new AuthenticationHeaderValue("Bearer", openRouter.ApiKey);

        if (!string.IsNullOrWhiteSpace(openRouter.SiteUrl))
        {
            openRouterRequest.Headers.TryAddWithoutValidation("HTTP-Referer", openRouter.SiteUrl);
        }

        if (!string.IsNullOrWhiteSpace(openRouter.AppName))
        {
            openRouterRequest.Headers.TryAddWithoutValidation("X-Title", openRouter.AppName);
        }

        openRouterRequest.Content = JsonContent(payload);
        return openRouterRequest;
    }

    /// <summary>
    /// Classic Azure OpenAI uses /openai/deployments/{deployment}/chat/completions.
    /// Foundry / unified v1 endpoints use {endpoint}/chat/completions with model in the body.
    /// </summary>
    internal static string BuildAzureChatCompletionsUrl(AzureOpenAIOptions azure)
    {
        var endpoint = azure.Endpoint.TrimEnd('/');
        if (endpoint.EndsWith("/openai/v1", StringComparison.OrdinalIgnoreCase))
        {
            return $"{endpoint}/chat/completions";
        }

        var resourceRoot = endpoint
            .Replace("/openai/v1", string.Empty, StringComparison.OrdinalIgnoreCase)
            .TrimEnd('/');
        var apiVersion = string.IsNullOrWhiteSpace(azure.ApiVersion) ? "2024-08-01-preview" : azure.ApiVersion;
        return $"{resourceRoot}/openai/deployments/{Uri.EscapeDataString(azure.Model)}/chat/completions?api-version={apiVersion}";
    }

    private static StringContent JsonContent(object payload)
    {
        var json = System.Text.Json.JsonSerializer.Serialize(payload, new System.Text.Json.JsonSerializerOptions
        {
            PropertyNamingPolicy = System.Text.Json.JsonNamingPolicy.CamelCase,
            DefaultIgnoreCondition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull
        });
        return new StringContent(json, System.Text.Encoding.UTF8, "application/json");
    }
}
