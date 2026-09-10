using Microsoft.IdentityModel.Tokens;

namespace WaiCoach.TeamsLiveMediaWorker.Services;

/// <summary>
/// Supplies issuer signing keys for Graph communications notification JWTs.
/// Production loads JWKS from OpenID metadata; tests inject a static RSA key.
/// </summary>
public interface IGraphNotificationSigningKeySource
{
    Task<IReadOnlyCollection<SecurityKey>> GetSigningKeysAsync(CancellationToken cancellationToken = default);
}
