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

    /// <summary>
    /// SSML speech rate used by every worker TTS path. -10% is deliberately
    /// conversational rather than the former accelerated +20%.
    /// </summary>
    public string SpeechSynthesisRate { get; set; } = "-10%";

    /// <summary>
    /// Silence after the learner pauses before a live utterance is finalized.
    /// 900 ms preserves normal mid-sentence pauses without adding excessive turn latency.
    /// Azure allows 100–5000 ms.
    /// </summary>
    public int SegmentationSilenceTimeoutMs { get; set; } = 900;
}
