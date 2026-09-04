namespace WaiCoach.Api.Options;

public class AzureSpeechOptions
{
    public const string SectionName = "AzureSpeech";

    public string SubscriptionKey { get; set; } = string.Empty;
    public string Region { get; set; } = "eastus";
    public string Language { get; set; } = "en-US";
    public string VoiceName { get; set; } = "en-US-JennyNeural";
}
