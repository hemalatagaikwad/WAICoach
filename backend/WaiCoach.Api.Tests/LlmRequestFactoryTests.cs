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
}
