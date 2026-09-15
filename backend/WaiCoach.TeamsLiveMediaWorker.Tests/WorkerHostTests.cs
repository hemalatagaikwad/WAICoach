using System.Net;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.Configuration;

namespace WaiCoach.TeamsLiveMediaWorker.Tests;

public sealed class WorkerHostTests : IClassFixture<WorkerWebApplicationFactory>
{
    private readonly WorkerWebApplicationFactory _factory;

    public WorkerHostTests(WorkerWebApplicationFactory factory)
    {
        _factory = factory;
    }

    [Fact]
    public async Task WorkerStarts_HealthEndpointReturnsOk()
    {
        var client = _factory.CreateClient();
        using var response = await client.GetAsync("/health");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var body = await response.Content.ReadAsStringAsync();
        Assert.Contains("ok", body, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task JoinEndpoint_AcceptsMeetingId()
    {
        var client = _factory.CreateClient();
        using var response = await client.PostAsync(
            $"/internal/join/{Guid.NewGuid():D}",
            content: null);
        Assert.Equal(HttpStatusCode.Accepted, response.StatusCode);
    }
}

public sealed class WorkerWebApplicationFactory : WebApplicationFactory<Program>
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
                ["Urls"] = "http://127.0.0.1:0"
            });
        });
    }
}
