namespace WaiCoach.TeamsLiveMediaWorker.Configuration;

public class MicrosoftGraphOptions
{
    public const string SectionName = "MicrosoftGraph";

    public string TenantId { get; set; } = string.Empty;
    public string ClientId { get; set; } = string.Empty;
    public string ClientSecret { get; set; } = string.Empty;
    public bool Enabled { get; set; }

    /// <summary>
    /// Allowed iss values for Graph communications notification JWTs.
    /// </summary>
    public List<string> NotificationIssuers { get; set; } = [];

    /// <summary>
    /// Extra allowed aud values. ClientId is always included when set.
    /// </summary>
    public List<string> NotificationAudiences { get; set; } = [];

    /// <summary>
    /// OpenID metadata URL that publishes the JWKS used to sign Graph calling notifications.
    /// </summary>
    public string OpenIdConfigurationUrl { get; set; } = string.Empty;

    /// <summary>
    /// When true, require appid or azp to match ClientId in addition to audience.
    /// </summary>
    public bool RequireAppIdClaim { get; set; } = true;

    /// <summary>Clock skew applied to nbf/exp. Clamped to 0–300 seconds.</summary>
    public int ClockSkewSeconds { get; set; } = 60;
}
