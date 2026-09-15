using System.Net;
using System.Net.Http.Headers;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using WaiCoach.TeamsLiveMediaWorker.Services;

namespace WaiCoach.TeamsLiveMediaWorker.Tests;

public sealed class GraphCallingEndpointTests : IClassFixture<GraphCallingWebApplicationFactory>
{
    private readonly HttpClient _client;

    public GraphCallingEndpointTests(GraphCallingWebApplicationFactory factory)
    {
        _client = factory.CreateClient();
    }

    [Fact]
    public async Task ValidGraphJwt_ReachesProcessNotificationAsync()
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, "/api/calling");
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", TestGraphJwt.Create());
        request.Content = new StringContent("{}", System.Text.Encoding.UTF8, "application/json");

        using var response = await _client.SendAsync(request);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    [Fact]
    public async Task ForgedJwt_IsUnauthorized()
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, "/api/calling");
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", "forged-token");
        request.Content = new StringContent("{}", System.Text.Encoding.UTF8, "application/json");

        using var response = await _client.SendAsync(request);

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task MissingAuthorization_IsUnauthorized()
    {
        using var response = await _client.PostAsync(
            "/api/calling",
            new StringContent("{}", System.Text.Encoding.UTF8, "application/json"));

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task ExpiredJwt_IsUnauthorized()
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, "/api/calling");
        request.Headers.Authorization = new AuthenticationHeaderValue(
            "Bearer",
            TestGraphJwt.Create(
                notBefore: DateTime.UtcNow.AddHours(-3),
                expires: DateTime.UtcNow.AddHours(-1)));
        request.Content = new StringContent("{}", System.Text.Encoding.UTF8, "application/json");

        using var response = await _client.SendAsync(request);

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }
}

public sealed class GraphCallingWebApplicationFactory : WebApplicationFactory<Program>
{
    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment("Development");
        builder.UseUrls("http://127.0.0.1:0");
        builder.ConfigureAppConfiguration((_, config) =>
        {
            config.AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["TeamsMedia:EnableLiveTeamsMedia"] = "false",
                ["TeamsMedia:HttpsListenPort"] = "0",
                ["TeamsMedia:ApiBaseUrl"] = "http://127.0.0.1:9",
                ["TeamsMedia:RunLocalTestTurns"] = "false",
                ["TeamsMedia:ListenUrl"] = "http://127.0.0.1:0",
                ["Urls"] = "http://127.0.0.1:0",
                ["MicrosoftGraph:TenantId"] = TestGraphJwt.TenantId,
                ["MicrosoftGraph:ClientId"] = TestGraphJwt.Audience,
                ["MicrosoftGraph:RequireAppIdClaim"] = "true",
                ["MicrosoftGraph:ClockSkewSeconds"] = "60",
                ["MicrosoftGraph:NotificationIssuers:0"] = "https://graph.microsoft.com",
                ["MicrosoftGraph:NotificationIssuers:1"] = "https://api.botframework.com"
            });
        });
        builder.ConfigureTestServices(services =>
        {
            foreach (var existing in services
                .Where(d => d.ServiceType == typeof(IGraphNotificationSigningKeySource))
                .ToList())
            {
                services.Remove(existing);
            }

            services.AddSingleton<IGraphNotificationSigningKeySource>(TestGraphJwt.KeySource);
        });
    }
}
