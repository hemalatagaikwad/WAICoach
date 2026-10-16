using WaiCoach.Api.Options;
using WaiCoach.Api.Services;

namespace WaiCoach.Api.Tests;

public class LlmRequestFactoryTests
{
    [Fact]
    public void BuildAzureChatCompletionsUrl_UsesV1PathWhenEndpointIncludesOpenAiV1()
    {
        var url = LlmRequestFactory.BuildAzureChatCompletionsUrl(new AzureOpenAIOptions
        {
            Endpoint = "https://example.openai.azure.com/openai/v1",
            Model = "gpt-5.4-mini"
        });

        Assert.Equal("https://example.openai.azure.com/openai/v1/chat/completions", url);
    }

    [Fact]
    public void BuildAzureChatCompletionsUrl_UsesClassicDeploymentPathOtherwise()
    {
        var url = LlmRequestFactory.BuildAzureChatCompletionsUrl(new AzureOpenAIOptions
        {
            Endpoint = "https://example.openai.azure.com",
            Model = "my-deployment",
            ApiVersion = "2024-08-01-preview"
        });

        Assert.Equal(
            "https://example.openai.azure.com/openai/deployments/my-deployment/chat/completions?api-version=2024-08-01-preview",
            url);
    }

    [Fact]
    public void AzureGpt5_SpokenReplyUsesLowReasoningEffort()
    {
        var payload = LlmRequestFactory.CreateChatPayload(
            new AzureOpenAIOptions
            {
                ApiKey = "key",
                Endpoint = "https://example.openai.azure.com/openai/v1",
                Model = "gpt-5.4-mini"
            },
            new OpenRouterOptions(),
            messages: Array.Empty<object>(),
            maxTokensOverride: 250,
            reasoningEffort: "minimal");

        var json = System.Text.Json.JsonSerializer.Serialize(payload);
        Assert.Contains("\"reasoning_effort\":\"minimal\"", json.Replace(" ", string.Empty));
        Assert.Contains("\"max_completion_tokens\":250", json.Replace(" ", string.Empty));
    }
}
