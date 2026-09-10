using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using System.Security.Cryptography;
using Microsoft.IdentityModel.Tokens;
using WaiCoach.TeamsLiveMediaWorker.Services;

namespace WaiCoach.TeamsLiveMediaWorker.Tests;

internal static class TestGraphJwt
{
    public const string Issuer = "https://graph.microsoft.com";
    public const string Audience = "11111111-1111-1111-1111-111111111111";
    public const string TenantId = "22222222-2222-2222-2222-222222222222";

    public static readonly RsaSecurityKey SigningKey;
    public static readonly RsaSecurityKey OtherKey;
    public static readonly IGraphNotificationSigningKeySource KeySource;

    static TestGraphJwt()
    {
        SigningKey = new RsaSecurityKey(RSA.Create(2048)) { KeyId = "test-graph-key" };
        OtherKey = new RsaSecurityKey(RSA.Create(2048)) { KeyId = "other-key" };
        KeySource = new StaticSigningKeySource(SigningKey);
    }

    public static string Create(
        string? issuer = null,
        string? audience = null,
        string? tenantId = null,
        string? appId = null,
        DateTime? notBefore = null,
        DateTime? expires = null,
        SecurityKey? signingKey = null,
        bool includeAppId = true,
        bool includeTenant = true)
    {
        var now = DateTime.UtcNow;
        var claims = new List<Claim>();
        if (includeTenant)
        {
            var tenant = tenantId ?? TenantId;
            claims.Add(new Claim("tid", tenant));
            claims.Add(new Claim(GraphNotificationJwtValidator.TenantClaim, tenant));
        }

        if (includeAppId)
        {
            claims.Add(new Claim("appid", appId ?? Audience));
        }

        var token = new JwtSecurityToken(
            issuer ?? Issuer,
            audience ?? Audience,
            claims,
            notBefore ?? now.AddMinutes(-1),
            expires ?? now.AddHours(1),
            new SigningCredentials(signingKey ?? SigningKey, SecurityAlgorithms.RsaSha256));

        return new JwtSecurityTokenHandler().WriteToken(token);
    }

    internal sealed class StaticSigningKeySource : IGraphNotificationSigningKeySource
    {
        private readonly IReadOnlyCollection<SecurityKey> _keys;

        public StaticSigningKeySource(params SecurityKey[] keys)
        {
            _keys = keys;
        }

        public Task<IReadOnlyCollection<SecurityKey>> GetSigningKeysAsync(
            CancellationToken cancellationToken = default)
            => Task.FromResult(_keys);
    }
}
