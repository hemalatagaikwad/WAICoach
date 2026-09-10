namespace WaiCoach.TeamsLiveMediaWorker.Services;

/// <summary>
/// Testable wrapper around the Graph/Skype IAudioSocket. The live pipeline never
/// touches Microsoft.Skype.Bots.Media types directly.
/// </summary>
public interface ITeamsAudioTransport
{
    bool IsConnected { get; }

    bool IsPlaying { get; set; }

    event Action<byte[]>? PcmReceived;

    event Action? Disconnected;

    Task WaitUntilSendReadyAsync(CancellationToken cancellationToken);

    bool TrySendFrame(byte[] pcmFrame, long timestamp);

    void Detach();
}
