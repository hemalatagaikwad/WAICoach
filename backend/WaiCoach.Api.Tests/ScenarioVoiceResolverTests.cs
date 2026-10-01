using WaiCoach.Api.Entities;
using WaiCoach.Api.Options;
using WaiCoach.Api.Services;
using MicrosoftOptions = Microsoft.Extensions.Options.Options;

namespace WaiCoach.Api.Tests;

public sealed class ScenarioVoiceResolverTests
{
    private readonly ScenarioVoiceResolver _resolver = new(
        MicrosoftOptions.Create(new AzureSpeechOptions { VoiceName = "en-US-JennyNeural" }));

    [Fact]
    public void Resolve_UsesScenarioVoiceNameWhenSet()
    {
        var scenario = new Scenario { VoiceName = "en-US-DavisNeural", PersonaGender = "Female" };
        Assert.Equal("en-US-DavisNeural", _resolver.Resolve(scenario));
    }

    [Fact]
    public void Resolve_UsesPersonaVoiceWhenScenarioVoiceEmpty()
    {
        var persona = new Persona { VoiceName = "en-US-GuyNeural", Gender = "Male" };
        var scenario = new Scenario { PersonaGender = "Male" };
        Assert.Equal("en-US-GuyNeural", _resolver.Resolve(scenario, persona));
    }

    [Fact]
    public void Resolve_MapsMaleGenderToGuyVoice()
    {
        var scenario = new Scenario { PersonaGender = "Male" };
        Assert.Equal(CustomerVoiceCatalog.DefaultMaleVoice, _resolver.Resolve(scenario));
    }

    [Fact]
    public void Resolve_MapsNeutralGenderToNeutralVoice()
    {
        var scenario = new Scenario { PersonaGender = "Neutral" };
        Assert.Equal(CustomerVoiceCatalog.DefaultNeutralVoice, _resolver.Resolve(scenario));
    }

    [Fact]
    public void Resolve_FallsBackToAppDefaultWhenGenderUnset()
    {
        var scenario = new Scenario { PersonaGender = string.Empty };
        Assert.Equal("en-US-JennyNeural", _resolver.Resolve(scenario));
    }
}
