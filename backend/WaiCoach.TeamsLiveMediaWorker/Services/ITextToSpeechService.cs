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

    /// <summary>
    /// Starts synthesizing a line in the background so the next <see cref="SynthesizeStreamingAsync"/>
    /// call for the same text and voice can play it without waiting for Azure Speech.
    /// </summary>
    Task PrefetchAsync(string text, string? voiceName = null) => Task.CompletedTask;
}
