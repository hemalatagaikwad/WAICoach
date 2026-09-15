using System.Net;
using System.Text;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using WaiCoach.TeamsLiveMediaWorker.Clients;
using WaiCoach.TeamsLiveMediaWorker.Configuration;

namespace WaiCoach.TeamsLiveMediaWorker.Tests;

public sealed class WaiCoachApiClientTests
{
    [Fact]
    public async Task SendLearnerMessage_UsesSkipTeamsSpeak_SoExistingOneOnOneFlowIsUnchanged()
    {
        var handler = new CaptureHandler();
        using var http = new HttpClient(handler);
        var client = new WaiCoachApiClient(
            http,
            Options.Create(new TeamsMediaOptions { ApiBaseUrl = "http://localhost:5288" }),
            NullLogger<WaiCoachApiClient>.Instance);

        await client.SendLearnerMessageAsync(Guid.Parse("aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa"), "hello");

        Assert.NotNull(handler.Last);
        Assert.Contains("skipTeamsSpeak=true", handler.Last!.RequestUri!.Query, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("spokenTurn=true", handler.Last.RequestUri.Query, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("/api/sessions/", handler.Last.RequestUri.AbsolutePath, StringComparison.OrdinalIgnoreCase);
    }

    private sealed class CaptureHandler : HttpMessageHandler
    {
        public HttpRequestMessage? Last { get; private set; }

        protected override Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request,
            CancellationToken cancellationToken)
        {
            Last = request;
            var json = """{"userMessage":{"message":"hello"},"aiMessage":{"message":"hi there"}}""";
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(json, Encoding.UTF8, "application/json")
            });
        }
    }
}
