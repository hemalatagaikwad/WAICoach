namespace WaiCoach.TeamsLiveMediaWorker.Services;

public interface ITextToSpeechService
{
    Task<byte[]?> SynthesizePcmAsync(
        string text,
        CancellationToken cancellationToken = default,
        string? voiceName = null);

    Task SynthesizeStreamingAsync(
        string text,
        Action<byte[]> onPcmChunk,
        CancellationToken cancellationToken = default,
        string? voiceName = null);

    string WriteWavFile(byte[] pcm, int sampleRate = 16000, string fileName = "phase6.wav");
}
