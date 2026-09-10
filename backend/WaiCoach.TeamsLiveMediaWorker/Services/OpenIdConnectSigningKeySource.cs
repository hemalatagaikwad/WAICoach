using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.Protocols;
using Microsoft.IdentityModel.Protocols.OpenIdConnect;
using Microsoft.IdentityModel.Tokens;
using WaiCoach.TeamsLiveMediaWorker.Configuration;

namespace WaiCoach.TeamsLiveMediaWorker.Services;

public sealed class OpenIdConnectSigningKeySource : IGraphNotificationSigningKeySource
{
    private readonly MicrosoftGraphOptions _options;
    private readonly ILogger<OpenIdConnectSigningKeySource> _logger;
    private readonly object _gate = new();
    private ConfigurationManager<OpenIdConnectConfiguration>? _manager;

    public OpenIdConnectSigningKeySource(
        IOptions<MicrosoftGraphOptions> options,
        ILogger<OpenIdConnectSigningKeySource> logger)
    {
        _options = options.Value;
        _logger = logger;
    }

    public async Task<IReadOnlyCollection<SecurityKey>> GetSigningKeysAsync(
        CancellationToken cancellationToken = default)
    {
        var url = _options.OpenIdConfigurationUrl?.Trim();
        if (string.IsNullOrWhiteSpace(url))
        {
            throw new InvalidOperationException(
                "MicrosoftGraph:OpenIdConfigurationUrl is required to validate Graph notification JWTs.");
        }

        var manager = GetOrCreateManager(url);
        var config = await manager.GetConfigurationAsync(cancellationToken).ConfigureAwait(false);
        return config.SigningKeys.ToArray();
    }

    private ConfigurationManager<OpenIdConnectConfiguration> GetOrCreateManager(string url)
    {
        lock (_gate)
        {
            if (_manager is not null)
            {
                return _manager;
            }

            var requireHttps = url.StartsWith("https://", StringComparison.OrdinalIgnoreCase);
            _logger.LogInformation("Loading Graph notification signing keys from OpenID metadata.");
            _manager = new ConfigurationManager<OpenIdConnectConfiguration>(
                url,
                new OpenIdConnectConfigurationRetriever(),
                new HttpDocumentRetriever { RequireHttps = requireHttps });
            return _manager;
        }
    }
}
