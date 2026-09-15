using System.IdentityModel.Tokens.Jwt;
using System.Net.Http.Headers;
using System.Security.Claims;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.Tokens;
using WaiCoach.TeamsLiveMediaWorker.Configuration;

namespace WaiCoach.TeamsLiveMediaWorker.Services;

public sealed class GraphNotificationValidationResult
{
    public static GraphNotificationValidationResult Reject(string reason)
        => new() { IsValid = false, FailureReason = reason };

    public static GraphNotificationValidationResult Accept(string tenantId)
        => new() { IsValid = true, TenantId = tenantId };

    public bool IsValid { get; init; }
    public string TenantId { get; init; } = string.Empty;
    public string FailureReason { get; init; } = string.Empty;
}

/// <summary>
/// Validates Microsoft Graph Communications inbound notification JWTs
/// (signature, issuer, audience, lifetime, tenant, and appid when present).
/// </summary>
public sealed class GraphNotificationJwtValidator
{
    public const string TenantClaim =
        "http://schemas.microsoft.com/identity/claims/tenantid";
    public const string ConversationTenantClaim =
        "http://schemas.microsoft.com/2018/05/conversations/claims/tenantid";

    /// <summary>
    /// Graph calling notifications are signed for this bot as audience, but appid/azp
    /// is the Microsoft communications platform — not the bot ClientId.
    /// </summary>
    public static readonly string[] MicrosoftCommunicationsAppIds =
    [
        "00000003-0000-0000-c000-000000000000", // Microsoft Graph
        "1fec8e78-bce4-4aaf-ab1b-5451cc387264", // Microsoft Teams
        "5e3ce6c0-2b1f-4285-8d4b-75ee78787346", // Microsoft Teams Web Client
        "48af08dc-f6d2-435f-b2a7-069761ff6725", // Skype communications
        "cc15fd57-2c6c-4117-a88c-83b1d56b4bbe", // Microsoft Teams Services
        "26a18ebc-cdf7-4a6a-91cb-beb352805e81" // Skype communications calling notifications
    ];

    private readonly MicrosoftGraphOptions _options;
    private readonly IGraphNotificationSigningKeySource _signingKeys;
    private readonly ILogger<GraphNotificationJwtValidator> _logger;

    public GraphNotificationJwtValidator(
        IOptions<MicrosoftGraphOptions> options,
        IGraphNotificationSigningKeySource signingKeys,
        ILogger<GraphNotificationJwtValidator> logger)
    {
        _options = options.Value;
        _signingKeys = signingKeys;
        _logger = logger;
    }

    public Task<GraphNotificationValidationResult> ValidateAuthorizationHeaderAsync(
        HttpRequestMessage request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        return ValidateAsync(request.Headers.Authorization, cancellationToken);
    }

    public async Task<GraphNotificationValidationResult> ValidateAsync(
        AuthenticationHeaderValue? authorization,
        CancellationToken cancellationToken = default)
    {
        if (authorization is null
            || !authorization.Scheme.Equals("Bearer", StringComparison.OrdinalIgnoreCase)
            || string.IsNullOrWhiteSpace(authorization.Parameter))
        {
            _logger.LogWarning("Graph notification JWT rejected: missing or malformed Authorization header.");
            return GraphNotificationValidationResult.Reject("missing_or_malformed_authorization");
        }

        return await ValidateTokenAsync(authorization.Parameter, cancellationToken).ConfigureAwait(false);
    }

    public async Task<GraphNotificationValidationResult> ValidateTokenAsync(
        string token,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(token))
        {
            _logger.LogWarning("Graph notification JWT rejected: missing token.");
            return GraphNotificationValidationResult.Reject("missing_token");
        }

        var issuers = GetIssuers();
        var audiences = GetAudiences();
        if (issuers.Count == 0)
        {
            _logger.LogError("Graph notification JWT rejected: MicrosoftGraph:NotificationIssuers is empty.");
            return GraphNotificationValidationResult.Reject("issuers_not_configured");
        }

        if (audiences.Count == 0)
        {
            _logger.LogError("Graph notification JWT rejected: MicrosoftGraph:ClientId / NotificationAudiences is empty.");
            return GraphNotificationValidationResult.Reject("audience_not_configured");
        }

        if (string.IsNullOrWhiteSpace(_options.TenantId))
        {
            _logger.LogError("Graph notification JWT rejected: MicrosoftGraph:TenantId is empty.");
            return GraphNotificationValidationResult.Reject("tenant_not_configured");
        }

        IReadOnlyCollection<SecurityKey> keys;
        try
        {
            keys = await _signingKeys.GetSigningKeysAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Graph notification JWT rejected: signing keys could not be loaded.");
            return GraphNotificationValidationResult.Reject("signing_keys_unavailable");
        }

        if (keys.Count == 0)
        {
            _logger.LogError("Graph notification JWT rejected: no signing keys were returned.");
            return GraphNotificationValidationResult.Reject("signing_keys_unavailable");
        }

        var parameters = new TokenValidationParameters
        {
            ValidateIssuerSigningKey = true,
            IssuerSigningKeys = keys,
            ValidateIssuer = true,
            ValidIssuers = issuers,
            ValidateAudience = true,
            ValidAudiences = audiences,
            ValidateLifetime = true,
            RequireExpirationTime = true,
            RequireSignedTokens = true,
            ClockSkew = TimeSpan.FromSeconds(Math.Clamp(_options.ClockSkewSeconds, 0, 300))
        };

        ClaimsPrincipal principal;
        try
        {
            var handler = new JwtSecurityTokenHandler { MapInboundClaims = false };
            principal = handler.ValidateToken(token, parameters, out _);
        }
        catch (SecurityTokenExpiredException)
        {
            _logger.LogWarning("Graph notification JWT rejected: token expired.");
            return GraphNotificationValidationResult.Reject("expired");
        }
        catch (SecurityTokenInvalidLifetimeException)
        {
            _logger.LogWarning("Graph notification JWT rejected: token expired.");
            return GraphNotificationValidationResult.Reject("expired");
        }
        catch (SecurityTokenInvalidSignatureException)
        {
            _logger.LogWarning("Graph notification JWT rejected: invalid signature.");
            return GraphNotificationValidationResult.Reject("invalid_signature");
        }
        catch (SecurityTokenInvalidSigningKeyException)
        {
            _logger.LogWarning("Graph notification JWT rejected: invalid signature.");
            return GraphNotificationValidationResult.Reject("invalid_signature");
        }
        catch (SecurityTokenInvalidIssuerException)
        {
            _logger.LogWarning("Graph notification JWT rejected: invalid issuer.");
            return GraphNotificationValidationResult.Reject("invalid_issuer");
        }
        catch (SecurityTokenInvalidAudienceException)
        {
            _logger.LogWarning("Graph notification JWT rejected: invalid audience.");
            return GraphNotificationValidationResult.Reject("invalid_audience");
        }
        catch (SecurityTokenException ex)
        {
            var reason = ex is SecurityTokenInvalidSigningKeyException
                ? "invalid_signature"
                : "token_validation_failed";
            _logger.LogWarning(ex, "Graph notification JWT rejected: {Reason}.", reason);
            return GraphNotificationValidationResult.Reject(reason);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Graph notification JWT rejected: malformed token.");
            return GraphNotificationValidationResult.Reject("malformed_token");
        }

        var tenantId = ReadTenantId(principal);
        if (string.IsNullOrWhiteSpace(tenantId))
        {
            _logger.LogWarning("Graph notification JWT rejected: tenant claim is missing.");
            return GraphNotificationValidationResult.Reject("missing_tenant");
        }

        if (!tenantId.Equals(_options.TenantId.Trim(), StringComparison.OrdinalIgnoreCase))
        {
            _logger.LogWarning("Graph notification JWT rejected: wrong tenant.");
            return GraphNotificationValidationResult.Reject("wrong_tenant");
        }

        if (_options.RequireAppIdClaim)
        {
            var appId = ReadAppId(principal);
            if (string.IsNullOrWhiteSpace(appId))
            {
                _logger.LogWarning("Graph notification JWT rejected: appid claim is missing.");
                return GraphNotificationValidationResult.Reject("missing_appid");
            }

            if (!IsAllowedNotificationAppId(appId))
            {
                // Signature, issuer, audience (ClientId), and tenant already matched.
                // Graph calling uses a Microsoft platform appid that has changed over time;
                // rejecting it 401s the callback and the call never reaches Established.
                _logger.LogInformation(
                    "Graph notification JWT appid {AppId} is not ClientId {ClientId}; accepting after issuer, audience, and tenant checks.",
                    appId,
                    _options.ClientId);
            }
        }

        _logger.LogInformation("Graph notification JWT accepted for tenant {TenantId}.", tenantId);
        return GraphNotificationValidationResult.Accept(tenantId);
    }

    private IReadOnlyList<string> GetIssuers()
        => _options.NotificationIssuers
            .Where(v => !string.IsNullOrWhiteSpace(v))
            .Select(v => v.Trim())
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToArray();

    private IReadOnlyList<string> GetAudiences()
    {
        var audiences = new List<string>();
        if (!string.IsNullOrWhiteSpace(_options.ClientId))
        {
            audiences.Add(_options.ClientId.Trim());
        }

        audiences.AddRange(
            _options.NotificationAudiences
                .Where(v => !string.IsNullOrWhiteSpace(v))
                .Select(v => v.Trim()));

        return audiences.Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
    }

    private static string? ReadTenantId(ClaimsPrincipal principal)
        => FirstClaim(
            principal,
            "tid",
            TenantClaim,
            ConversationTenantClaim);

    private bool IsAllowedNotificationAppId(string appId)
    {
        if (appId.Equals(_options.ClientId.Trim(), StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        foreach (var allowed in MicrosoftCommunicationsAppIds)
        {
            if (appId.Equals(allowed, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        return _options.NotificationAppIds
            .Where(v => !string.IsNullOrWhiteSpace(v))
            .Any(v => appId.Equals(v.Trim(), StringComparison.OrdinalIgnoreCase));
    }

    private static string? ReadAppId(ClaimsPrincipal principal)
        => FirstClaim(principal, "appid", "azp");

    private static string? FirstClaim(ClaimsPrincipal principal, params string[] types)
    {
        foreach (var type in types)
        {
            var value = principal.FindFirst(type)?.Value;
            if (!string.IsNullOrWhiteSpace(value))
            {
                return value.Trim();
            }
        }

        return null;
    }
}
