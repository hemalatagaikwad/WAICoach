using System.Net.Http.Headers;
using Microsoft.Graph.Communications.Client.Authentication;
using Microsoft.Graph.Communications.Common.Telemetry;
using Microsoft.Identity.Client;

namespace WaiCoach.TeamsLiveMediaWorker.Services;

public sealed class GraphRequestAuthProvider : IRequestAuthenticationProvider
{
    private readonly string _appId;
    private readonly string _appSecret;
    private readonly string _tenantId;
    private readonly IGraphLogger _graphLogger;

    public GraphRequestAuthProvider(string appId, string appSecret, string tenantId, IGraphLogger graphLogger)
    {
        _appId = appId;
        _appSecret = appSecret;
        _tenantId = tenantId;
        _graphLogger = graphLogger;
    }

    public async Task AuthenticateOutboundRequestAsync(HttpRequestMessage request, string tenant)
    {
        tenant = string.IsNullOrWhiteSpace(tenant) ? _tenantId : tenant;
        var app = ConfidentialClientApplicationBuilder.Create(_appId)
            .WithAuthority($"https://login.microsoftonline.com/{tenant}")
            .WithClientSecret(_appSecret)
            .Build();

        var result = await app.AcquireTokenForClient(new[] { "https://graph.microsoft.com/.default" })
            .ExecuteAsync()
            .ConfigureAwait(false);

        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", result.AccessToken);
        _graphLogger.Log(System.Diagnostics.TraceLevel.Info, "Stamped Graph Communications request with an app token.");
    }

    public Task<RequestValidationResult> ValidateInboundRequestAsync(HttpRequestMessage request)
    {
        var token = request.Headers.Authorization?.Parameter;
        if (string.IsNullOrWhiteSpace(token))
        {
            return Task.FromResult(new RequestValidationResult { IsValid = false });
        }

        return Task.FromResult(new RequestValidationResult { IsValid = true, TenantId = _tenantId });
    }
}
