using WaiCoach.Api.Entities;
using WaiCoach.Api.Options;
using Microsoft.Extensions.Options;

namespace WaiCoach.Api.Services;

public interface IScenarioVoiceResolver
{
    string Resolve(Scenario scenario, Persona? persona = null);

    string Resolve(string? scenarioVoiceName, string? scenarioGender, Persona? persona, string? fallbackVoice = null);
}

public sealed class ScenarioVoiceResolver : IScenarioVoiceResolver
{
    private readonly AzureSpeechOptions _speech;

    public ScenarioVoiceResolver(IOptions<AzureSpeechOptions> speech)
    {
        _speech = speech.Value;
    }

    public string Resolve(Scenario scenario, Persona? persona = null)
        => Resolve(scenario.VoiceName, scenario.PersonaGender, persona);

    public string Resolve(
        string? scenarioVoiceName,
        string? scenarioGender,
        Persona? persona,
        string? fallbackVoice = null)
    {
        if (!string.IsNullOrWhiteSpace(scenarioVoiceName))
        {
            return scenarioVoiceName.Trim();
        }

        if (persona is not null && !string.IsNullOrWhiteSpace(persona.VoiceName))
        {
            return persona.VoiceName.Trim();
        }

        var gender = !string.IsNullOrWhiteSpace(scenarioGender)
            ? scenarioGender
            : persona?.Gender;

        if (!string.IsNullOrWhiteSpace(gender)
            && CustomerVoiceCatalog.IsValidGender(gender))
        {
            return CustomerVoiceCatalog.VoiceForGender(gender);
        }

        return string.IsNullOrWhiteSpace(fallbackVoice)
            ? _speech.VoiceName
            : fallbackVoice.Trim();
    }
}
