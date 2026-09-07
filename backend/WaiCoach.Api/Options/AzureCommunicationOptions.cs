namespace WaiCoach.Api.Options;

public class AzureCommunicationOptions
{
    public const string SectionName = "AzureCommunication";

    public string ConnectionString { get; set; } = string.Empty;

    /// <summary>
    /// Optional Azure AI / Cognitive Services endpoint for Call Automation TextSource TTS.
    /// Media streaming still uses the existing Azure Speech resource when this is empty.
    /// </summary>
    public string CognitiveServicesEndpoint { get; set; } = string.Empty;

    /// <summary>
    /// Public HTTPS origin ACS can reach for call events and audio playback
    /// (dev tunnel / ngrok / App Service), e.g. https://api.example.com
    /// </summary>
    public string CallbackBaseUrl { get; set; } = string.Empty;

    public string CallerDisplayName { get; set; } = "WAI Coach";

    /// <summary>Start calling the learner this many minutes before ScheduledAt.</summary>
    public int JoinLeadMinutes { get; set; } = 2;

    /// <summary>Keep trying to place the AI call this many minutes after ScheduledAt.</summary>
    public int JoinWindowMinutes { get; set; } = 90;

    public bool Enabled => !string.IsNullOrWhiteSpace(ConnectionString);
}
