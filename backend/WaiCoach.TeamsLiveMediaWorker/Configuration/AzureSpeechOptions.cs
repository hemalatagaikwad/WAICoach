namespace WaiCoach.TeamsLiveMediaWorker.Configuration;

/// <summary>
/// Mirrors WaiCoach.Api AzureSpeech settings.
/// </summary>
public class AzureSpeechOptions
{
    public const string SectionName = "AzureSpeech";

    public string SubscriptionKey { get; set; } = string.Empty;
    public string Region { get; set; } = "eastus";
    public string Language { get; set; } = "en-US";
    public string VoiceName { get; set; } = "en-US-JennyNeural";
}
