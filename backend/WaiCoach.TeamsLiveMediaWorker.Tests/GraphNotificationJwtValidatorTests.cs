using System.Net.Http.Headers;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Microsoft.Graph.Communications.Common.Telemetry;
using WaiCoach.TeamsLiveMediaWorker.Configuration;
using WaiCoach.TeamsLiveMediaWorker.Services;

namespace WaiCoach.TeamsLiveMediaWorker.Tests;

public sealed class GraphNotificationJwtValidatorTests
{
    [Fact]
    public async Task ValidGraphJwt_IsAccepted()
    {
        var validator = CreateValidator();
        var token = TestGraphJwt.Create();

        var result = await validator.ValidateTokenAsync(token);

        Assert.True(result.IsValid);
        Assert.Equal(TestGraphJwt.TenantId, result.TenantId);
        Assert.Equal(string.Empty, result.FailureReason);
    }

    [Fact]
    public async Task ExpiredJwt_IsRejected()
    {
        var validator = CreateValidator();
        var token = TestGraphJwt.Create(
            notBefore: DateTime.UtcNow.AddHours(-3),
            expires: DateTime.UtcNow.AddHours(-1));

        var result = await validator.ValidateTokenAsync(token);

        Assert.False(result.IsValid);
        Assert.Equal("expired", result.FailureReason);
    }

    [Fact]
    public async Task InvalidSignature_IsRejected()
    {
        var validator = CreateValidator();
        var token = TestGraphJwt.Create(signingKey: TestGraphJwt.OtherKey);

        var result = await validator.ValidateTokenAsync(token);

        Assert.False(result.IsValid);
        Assert.Equal("invalid_signature", result.FailureReason);
    }

    [Fact]
    public async Task InvalidIssuer_IsRejected()
    {
        var validator = CreateValidator();
        var token = TestGraphJwt.Create(issuer: "https://evil.example");

        var result = await validator.ValidateTokenAsync(token);

        Assert.False(result.IsValid);
        Assert.Equal("invalid_issuer", result.FailureReason);
    }

    [Fact]
    public async Task InvalidAudience_IsRejected()
    {
        var validator = CreateValidator();
        var token = TestGraphJwt.Create(audience: Guid.NewGuid().ToString());

        var result = await validator.ValidateTokenAsync(token);

        Assert.False(result.IsValid);
        Assert.Equal("invalid_audience", result.FailureReason);
    }

    [Fact]
    public async Task MicrosoftGraphCommunicationsAppId_IsAccepted()
    {
        var validator = CreateValidator();
        var token = TestGraphJwt.Create(appId: GraphNotificationJwtValidator.MicrosoftCommunicationsAppIds[0]);

        var result = await validator.ValidateTokenAsync(token);

        Assert.True(result.IsValid);
        Assert.Equal(string.Empty, result.FailureReason);
    }

    [Fact]
    public async Task UnknownAppId_IsAcceptedWhenAudienceAndTenantMatch()
    {
        var validator = CreateValidator();
        var token = TestGraphJwt.Create(appId: Guid.NewGuid().ToString());

        var result = await validator.ValidateTokenAsync(token);

        Assert.True(result.IsValid);
        Assert.Equal(string.Empty, result.FailureReason);
    }

    [Fact]
    public async Task MissingAppId_IsRejectedWhenRequired()
    {
        var validator = CreateValidator();
        var token = TestGraphJwt.Create(includeAppId: false);

        var result = await validator.ValidateTokenAsync(token);

        Assert.False(result.IsValid);
        Assert.Equal("missing_appid", result.FailureReason);
    }

    [Fact]
    public async Task WrongTenant_IsRejected()
    {
        var validator = CreateValidator();
        var token = TestGraphJwt.Create(tenantId: Guid.NewGuid().ToString());

        var result = await validator.ValidateTokenAsync(token);

        Assert.False(result.IsValid);
        Assert.Equal("wrong_tenant", result.FailureReason);
    }

    [Fact]
    public async Task MissingAuthorizationHeader_IsRejected()
    {
        var validator = CreateValidator();
        using var request = new HttpRequestMessage(HttpMethod.Post, "https://bot.example/api/calling");

        var result = await validator.ValidateAuthorizationHeaderAsync(request);

        Assert.False(result.IsValid);
        Assert.Equal("missing_or_malformed_authorization", result.FailureReason);
    }

    [Fact]
    public async Task MalformedAuthorizationHeader_IsRejected()
    {
        var validator = CreateValidator();
        using var request = new HttpRequestMessage(HttpMethod.Post, "https://bot.example/api/calling");
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", "not-a-jwt");

        var result = await validator.ValidateAuthorizationHeaderAsync(request);

        Assert.False(result.IsValid);
        Assert.True(
            result.FailureReason is "malformed_token" or "token_validation_failed",
            result.FailureReason);
    }

    [Fact]
    public async Task NonBearerScheme_IsRejected()
    {
        var validator = CreateValidator();
        using var request = new HttpRequestMessage(HttpMethod.Post, "https://bot.example/api/calling");
        request.Headers.Authorization = new AuthenticationHeaderValue("Basic", "abc");

        var result = await validator.ValidateAuthorizationHeaderAsync(request);

        Assert.False(result.IsValid);
        Assert.Equal("missing_or_malformed_authorization", result.FailureReason);
    }

    [Fact]
    public async Task ValidJwt_ReachesRequestAuthenticationProvider()
    {
        var validator = CreateValidator();
        var provider = new GraphRequestAuthProvider(
            Options.Create(CreateOptions()),
            validator,
            new GraphLogger("tests"));

        using var request = new HttpRequestMessage(HttpMethod.Post, "https://bot.example/api/calling");
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", TestGraphJwt.Create());

        var result = await provider.ValidateInboundRequestAsync(request);

        Assert.True(result.IsValid);
        Assert.Equal(TestGraphJwt.TenantId, result.TenantId);
    }

    [Fact]
    public async Task ForgedJwt_IsRejectedByRequestAuthenticationProvider()
    {
        var validator = CreateValidator();
        var provider = new GraphRequestAuthProvider(
            Options.Create(CreateOptions()),
            validator,
            new GraphLogger("tests"));

        using var request = new HttpRequestMessage(HttpMethod.Post, "https://bot.example/api/calling");
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", "forged-token");

        var result = await provider.ValidateInboundRequestAsync(request);

        Assert.False(result.IsValid);
        Assert.True(string.IsNullOrEmpty(result.TenantId));
    }

    [Fact]
    public async Task GraphHttpAdapter_PreservesBearerTokenForProcessNotification()
    {
        var token = TestGraphJwt.Create();
        var context = new DefaultHttpContext();
        context.Request.Method = "POST";
        context.Request.Scheme = "https";
        context.Request.Host = new HostString("bot.example");
        context.Request.Path = "/api/calling";
        context.Request.Headers.Authorization = "Bearer " + token;
        context.Request.Body = new MemoryStream("{}"u8.ToArray());
        context.Request.ContentType = "application/json";
        context.Request.ContentLength = 2;

        using var message = await GraphHttpAdapter.ToRequestMessageAsync(context.Request);

        Assert.Equal("Bearer", message.Headers.Authorization?.Scheme);
        Assert.Equal(token, message.Headers.Authorization?.Parameter);
    }

    private static GraphNotificationJwtValidator CreateValidator()
        => new(
            Options.Create(CreateOptions()),
            TestGraphJwt.KeySource,
            NullLogger<GraphNotificationJwtValidator>.Instance);

    private static MicrosoftGraphOptions CreateOptions()
        => new()
        {
            TenantId = TestGraphJwt.TenantId,
            ClientId = TestGraphJwt.Audience,
            RequireAppIdClaim = true,
            ClockSkewSeconds = 60,
            OpenIdConfigurationUrl = "https://example.invalid/.well-known/openid-configuration",
            NotificationIssuers = ["https://graph.microsoft.com", "https://api.botframework.com"]
        };
}
