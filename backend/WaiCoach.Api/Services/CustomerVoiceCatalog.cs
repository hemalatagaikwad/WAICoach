using WaiCoach.Api.DTOs.Admin;

namespace WaiCoach.Api.Services;

/// <summary>Azure Neural voices and gender → voice defaults for customer personas.</summary>
public static class CustomerVoiceCatalog
{
    public const string GenderMale = "Male";
    public const string GenderFemale = "Female";
    public const string GenderNeutral = "Neutral";

    public const string DefaultMaleVoice = "en-US-GuyNeural";
    public const string DefaultFemaleVoice = "en-US-JennyNeural";
    public const string DefaultNeutralVoice = "en-US-AriaNeural";

    private static readonly IReadOnlyList<CustomerVoiceOptionDto> Voices =
    [
        new() { VoiceName = "en-US-JennyNeural", Label = "Jenny (US, female)", Gender = GenderFemale },
        new() { VoiceName = "en-US-AriaNeural", Label = "Aria (US, female)", Gender = GenderFemale },
        new() { VoiceName = "en-US-GuyNeural", Label = "Guy (US, male)", Gender = GenderMale },
        new() { VoiceName = "en-US-DavisNeural", Label = "Davis (US, male)", Gender = GenderMale },
        new() { VoiceName = "en-US-JasonNeural", Label = "Jason (US, male)", Gender = GenderMale },
        new() { VoiceName = "en-US-TonyNeural", Label = "Tony (US, male)", Gender = GenderMale },
        new() { VoiceName = "en-US-SaraNeural", Label = "Sara (US, female)", Gender = GenderFemale },
        new() { VoiceName = "en-GB-SoniaNeural", Label = "Sonia (UK, female)", Gender = GenderFemale },
        new() { VoiceName = "en-GB-RyanNeural", Label = "Ryan (UK, male)", Gender = GenderMale },
    ];

    public static IReadOnlyList<CustomerVoiceOptionDto> All => Voices;

    public static IReadOnlyList<CustomerGenderOptionDto> Genders =>
    [
        new() { Code = GenderMale, Label = "Male", DefaultVoiceName = DefaultMaleVoice },
        new() { Code = GenderFemale, Label = "Female", DefaultVoiceName = DefaultFemaleVoice },
        new() { Code = GenderNeutral, Label = "Neutral", DefaultVoiceName = DefaultNeutralVoice },
    ];

    public static bool IsValidGender(string? gender)
        => gender is GenderMale or GenderFemale or GenderNeutral;

    public static string NormalizeGender(string? gender)
    {
        if (string.IsNullOrWhiteSpace(gender))
        {
            return GenderNeutral;
        }

        var trimmed = gender.Trim();
        if (trimmed.Equals(GenderMale, StringComparison.OrdinalIgnoreCase))
        {
            return GenderMale;
        }

        if (trimmed.Equals(GenderFemale, StringComparison.OrdinalIgnoreCase))
        {
            return GenderFemale;
        }

        return GenderNeutral;
    }

    public static string VoiceForGender(string? gender)
    {
        return NormalizeGender(gender) switch
        {
            GenderMale => DefaultMaleVoice,
            GenderFemale => DefaultFemaleVoice,
            _ => DefaultNeutralVoice,
        };
    }

    public static string DefaultVoiceForGender(string? gender, string? explicitVoiceName)
    {
        if (!string.IsNullOrWhiteSpace(explicitVoiceName))
        {
            return explicitVoiceName.Trim();
        }

        return VoiceForGender(gender);
    }
}
