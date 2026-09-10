using Microsoft.Extensions.Configuration;

namespace WaiCoach.TeamsLiveMediaWorker.Configuration;

/// <summary>
/// Maps convenience environment variables onto the TeamsMedia options section.
/// ASP.NET Core already binds TeamsMedia__EnableLiveTeamsMedia; this also accepts EnableLiveTeamsMedia.
/// </summary>
public static class LiveMediaConfiguration
{
    public const string EnableLiveTeamsMediaKey = "EnableLiveTeamsMedia";
    public const string TeamsMediaEnableKey = "TeamsMedia:EnableLiveTeamsMedia";

    public static void ApplyEnvironmentAliases(ConfigurationManager configuration)
    {
        ArgumentNullException.ThrowIfNull(configuration);

        configuration.AddEnvironmentVariables();
        CopyConvenienceAlias(configuration);
    }

    /// <summary>
    /// Copies EnableLiveTeamsMedia onto TeamsMedia:EnableLiveTeamsMedia when the convenience key is set.
    /// </summary>
    public static void CopyConvenienceAlias(ConfigurationManager configuration)
    {
        ArgumentNullException.ThrowIfNull(configuration);

        var alias = configuration[EnableLiveTeamsMediaKey];
        if (string.IsNullOrWhiteSpace(alias))
        {
            return;
        }

        configuration.AddInMemoryCollection(new Dictionary<string, string?>
        {
            [TeamsMediaEnableKey] = alias
        });
    }

    public static bool IsEnabled(IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(configuration);
        return configuration.GetValue(TeamsMediaEnableKey, false)
            || configuration.GetValue(EnableLiveTeamsMediaKey, false);
    }
}
