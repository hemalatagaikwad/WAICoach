using System.Net.Http.Headers;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Options;
using WaiCoach.Api.Options;
using WaiCoach.Api.Services;

namespace WaiCoach.Api.Controllers;

/// <summary>
/// Development-only helper to list Azure OpenAI deployments for this resource.
/// </summary>
[ApiController]
[Route("api/diagnostics")]
public class DiagnosticsController : ControllerBase
{
    private readonly AzureOpenAIOptions _azure;
    private readonly IHttpClientFactory _httpClientFactory;
    private readonly IWebHostEnvironment _environment;

    public DiagnosticsController(
        IOptions<AzureOpenAIOptions> azure,
        IHttpClientFactory httpClientFactory,
        IWebHostEnvironment environment)
    {
        _azure = azure.Value;
        _httpClientFactory = httpClientFactory;
        _environment = environment;
    }

    [HttpGet("azure-openai-deployments")]
    public async Task<IActionResult> ListAzureOpenAIDeployments(CancellationToken cancellationToken)
    {
        if (!_environment.IsDevelopment())
        {
            return NotFound();
        }

        if (string.IsNullOrWhiteSpace(_azure.ApiKey) || string.IsNullOrWhiteSpace(_azure.Endpoint))
        {
            return BadRequest(new { message = "AzureOpenAI ApiKey/Endpoint are not configured." });
        }

        if (LlmRequestFactory.UsesAzureV1Endpoint(_azure))
        {
            var endpoint = _azure.Endpoint.TrimEnd('/');
            return Ok(new
            {
                configuredModel = _azure.Model,
                apiStyle = "azure-openai-v1",
                chatCompletionsUrl = $"{endpoint}/chat/completions",
                message = "Foundry v1 endpoint: deployment/model name is sent in the JSON body, not the URL path."
            });
        }

        var resourceRoot = _azure.Endpoint.TrimEnd('/').TrimEnd('/');
        var apiVersion = string.IsNullOrWhiteSpace(_azure.ApiVersion) ? "2024-08-01-preview" : _azure.ApiVersion;
        var url = $"{resourceRoot}/openai/deployments?api-version={apiVersion}";

        var client = _httpClientFactory.CreateClient();
        using var request = new HttpRequestMessage(HttpMethod.Get, url);
        request.Headers.TryAddWithoutValidation("api-key", _azure.ApiKey);
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", _azure.ApiKey);

        using var response = await client.SendAsync(request, cancellationToken);
        var body = await response.Content.ReadAsStringAsync(cancellationToken);

        return StatusCode((int)response.StatusCode, new
        {
            configuredModel = _azure.Model,
            requestedUrl = url,
            azureStatus = (int)response.StatusCode,
            azureBody = body
        });
    }
}
