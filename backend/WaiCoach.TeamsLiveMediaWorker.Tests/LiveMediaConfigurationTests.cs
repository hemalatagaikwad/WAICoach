using Microsoft.Extensions.Configuration;
using WaiCoach.TeamsLiveMediaWorker.Configuration;

namespace WaiCoach.TeamsLiveMediaWorker.Tests;

public sealed class LiveMediaConfigurationTests
{
    [Fact]
    public void EnableLiveTeamsMedia_DefaultsToFalse()
    {
        var configuration = new ConfigurationManager();
        configuration.AddInMemoryCollection(new Dictionary<string, string?>());
        var options = new TeamsMediaOptions();
        configuration.GetSection(TeamsMediaOptions.SectionName).Bind(options);
        Assert.False(options.EnableLiveTeamsMedia);
        Assert.False(LiveMediaConfiguration.IsEnabled(configuration));
    }

    [Fact]
    public void EnableLiveTeamsMedia_ConvenienceAlias_IsCopiedIntoTeamsMediaSection()
    {
        var configuration = new ConfigurationManager();
        configuration.AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["EnableLiveTeamsMedia"] = "true"
        });

        LiveMediaConfiguration.CopyConvenienceAlias(configuration);

        var options = new TeamsMediaOptions();
        configuration.GetSection(TeamsMediaOptions.SectionName).Bind(options);
        Assert.True(options.EnableLiveTeamsMedia);
        Assert.True(LiveMediaConfiguration.IsEnabled(configuration));
    }

    [Fact]
    public void EnableLiveTeamsMedia_SectionKey_IsReadWithoutAlias()
    {
        var configuration = new ConfigurationManager();
        configuration.AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["TeamsMedia:EnableLiveTeamsMedia"] = "true"
        });

        var options = new TeamsMediaOptions();
        configuration.GetSection(TeamsMediaOptions.SectionName).Bind(options);
        Assert.True(options.EnableLiveTeamsMedia);
    }

    [Fact]
    public void EnableLiveTeamsMedia_CanStayDisabled()
    {
        var configuration = new ConfigurationManager();
        configuration.AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["EnableLiveTeamsMedia"] = "false",
            ["TeamsMedia:EnableLiveTeamsMedia"] = "false"
        });

        LiveMediaConfiguration.CopyConvenienceAlias(configuration);

        var options = new TeamsMediaOptions();
        configuration.GetSection(TeamsMediaOptions.SectionName).Bind(options);
        Assert.False(options.EnableLiveTeamsMedia);
    }
}
