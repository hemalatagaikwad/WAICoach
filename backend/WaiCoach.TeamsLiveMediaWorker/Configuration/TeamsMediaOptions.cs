namespace WaiCoach.TeamsLiveMediaWorker.Configuration;

public class TeamsMediaOptions
{
    public const string SectionName = "TeamsMedia";

    /// <summary>Existing WaiCoach.Api origin, e.g. http://localhost:5288</summary>
    public string ApiBaseUrl { get; set; } = "http://localhost:5288";

    public int RequestTimeoutSeconds { get; set; } = 90;

    /// <summary>
    /// Optional 16-bit PCM WAV. When empty, Phase 4 synthesizes a test utterance when Speech is configured.
    /// </summary>
    public string TestWavPath { get; set; } = string.Empty;

    public int SampleRate { get; set; } = 16000;

    public int FrameDurationMilliseconds { get; set; } = 20;

    /// <summary>RMS energy that qualifies an incoming frame as speech during coach playback.</summary>
    public double BargeInVoiceRmsThreshold { get; set; } = 1800;

    /// <summary>Do not treat media immediately after TTS starts as an interruption.</summary>
    public int BargeInInitialGraceMilliseconds { get; set; } = 300;

    /// <summary>Required sustained voiced audio before stopping the coach's playback.</summary>
    public int BargeInSustainedSpeechMilliseconds { get; set; } = 450;

    /// <summary>Maximum quiet gap allowed within a sustained participant interruption.</summary>
    public int BargeInMaximumSilentGapMilliseconds { get; set; } = 80;

    /// <summary>Reuse this practice session. Empty = create one from TestScenarioId or the first scenario.</summary>
    public Guid TestSessionId { get; set; }

    public Guid TestScenarioId { get; set; }

    public Guid TestUserId { get; set; }

    /// <summary>
    /// When true, initialize Graph application-hosted media and send/receive live PCM in Teams.
    /// Requires Windows x64, a matching SSL cert, public FQDN, and UDP/TCP media ports.
    /// Set via TeamsMedia:EnableLiveTeamsMedia, TeamsMedia__EnableLiveTeamsMedia, or EnableLiveTeamsMedia.
    /// </summary>
    public bool EnableLiveTeamsMedia { get; set; }

    public string NotificationUrl { get; set; } = string.Empty;

    public string CertificateThumbprint { get; set; } = string.Empty;

    public string ServiceFqdn { get; set; } = string.Empty;

    /// <summary>Public IPv4 of this worker host. Empty = 0.0.0.0 (IPAddress.Any).</summary>
    public string InstancePublicIpAddress { get; set; } = string.Empty;

    public int MediaInternalPort { get; set; } = 8445;

    public int MediaPublicPort { get; set; } = 8445;

    /// <summary>
    /// UDP/TCP range advertised to Teams for RTP. Must not overlap InstanceInternalPort (8445).
    /// Open this range inbound from Teams and outbound to 52.112.0.0/14 and 52.122.0.0/15.
    /// </summary>
    public int MediaUdpMinPort { get; set; } = 8446;

    public int MediaUdpMaxPort { get; set; } = 9445;

    /// <summary>
    /// HTTPS port Graph uses for /api/calling when IIS:443 is unreachable. 0 = do not bind HTTPS.
    /// </summary>
    public int HttpsListenPort { get; set; }

    /// <summary>Calendar meeting to join with live media. Empty = skip join.</summary>
    public Guid TestMeetingId { get; set; }

    /// <summary>How many learner utterances to run locally when Teams live audio is not attached.</summary>
    public int MaxTestTurns { get; set; } = 2;

    /// <summary>When true, run the local STT→GPT→TTS loop on startup (no Join live click).</summary>
    public bool RunLocalTestTurns { get; set; }

    /// <summary>HTTP listen address for Join live notifications from the API.</summary>
    public string ListenUrl { get; set; } = "http://localhost:5290";

    /// <summary>
    /// After the scheduled end time, the coach asks in Teams whether to continue. Role-play meetings only.
    /// </summary>
    public bool MeetingCheckInEnabled { get; set; } = true;

    /// <summary>Minutes added each time the learner says yes, and the wait before the next question.</summary>
    public int MeetingCheckInExtensionMinutes { get; set; } = 5;

    /// <summary>Maximum number of "yes" answers. After this many, the coach ends the session.</summary>
    public int MeetingCheckInMaxExtensions { get; set; } = 3;

    /// <summary>How long the coach waits for a yes or no before ending the session.</summary>
    public int MeetingCheckInAnswerTimeoutSeconds { get; set; } = 45;
}
