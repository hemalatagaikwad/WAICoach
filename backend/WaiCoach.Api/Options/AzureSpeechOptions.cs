namespace WaiCoach.Api.Options;

public class AzureSpeechOptions
{
    public const string SectionName = "AzureSpeech";

    public string SubscriptionKey { get; set; } = string.Empty;
    public string Region { get; set; } = "eastus";
    public string Language { get; set; } = "en-US";
    public string VoiceName { get; set; } = "en-US-JennyNeural";

    /// <summary>SSML rate used by API speech output. Keeps API and live-worker voices consistent.</summary>
    public string SpeechSynthesisRate { get; set; } = "-10%";

    /// <summary>Silence after a speaker pause before a recognizer finalizes the utterance.</summary>
    public int SegmentationSilenceTimeoutMs { get; set; } = 900;
}
