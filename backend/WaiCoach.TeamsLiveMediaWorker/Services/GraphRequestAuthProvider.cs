using System.Net.Http.Headers;
using Microsoft.Extensions.Options;
using Microsoft.Graph.Communications.Client.Authentication;
using Microsoft.Graph.Communications.Common.Telemetry;
using Microsoft.Identity.Client;
using WaiCoach.TeamsLiveMediaWorker.Configuration;

namespace WaiCoach.TeamsLiveMediaWorker.Services;

public sealed class GraphRequestAuthProvider : IRequestAuthenticationProvider
{
    private readonly MicrosoftGraphOptions _graph;
    private readonly GraphNotificationJwtValidator _jwtValidator;
    private readonly IGraphLogger _graphLogger;

    public GraphRequestAuthProvider(
        IOptions<MicrosoftGraphOptions> graph,
        GraphNotificationJwtValidator jwtValidator,
        IGraphLogger graphLogger)
    {
        _graph = graph.Value;
        _jwtValidator = jwtValidator;
        _graphLogger = graphLogger;
    }

    /// <summary>
    /// Used when the communications client is built inside <see cref="TeamsCallService"/>.
    /// </summary>
    public GraphRequestAuthProvider(
        MicrosoftGraphOptions graph,
        GraphNotificationJwtValidator jwtValidator,
        IGraphLogger graphLogger)
        : this(Microsoft.Extensions.Options.Options.Create(graph), jwtValidator, graphLogger)
    {
    }

    public async Task AuthenticateOutboundRequestAsync(HttpRequestMessage request, string tenant)
    {
        tenant = string.IsNullOrWhiteSpace(tenant) ? _graph.TenantId : tenant;
        var app = ConfidentialClientApplicationBuilder.Create(_graph.ClientId)
            .WithAuthority($"https://login.microsoftonline.com/{tenant}")
            .WithClientSecret(_graph.ClientSecret)
            .Build();

        var result = await app.AcquireTokenForClient(new[] { "https://graph.microsoft.com/.default" })
            .ExecuteAsync()
            .ConfigureAwait(false);

        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", result.AccessToken);
        _graphLogger.Log(System.Diagnostics.TraceLevel.Info, "Stamped Graph Communications request with an app token.");
    }

    public async Task<RequestValidationResult> ValidateInboundRequestAsync(HttpRequestMessage request)
    {
        var result = await _jwtValidator.ValidateAuthorizationHeaderAsync(request).ConfigureAwait(false);
        if (!result.IsValid)
        {
            return new RequestValidationResult { IsValid = false };
        }

        return new RequestValidationResult { IsValid = true, TenantId = result.TenantId };
    }
}
