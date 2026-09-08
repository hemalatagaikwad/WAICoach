using Microsoft.CognitiveServices.Speech;
using Microsoft.Extensions.Options;
using WaiCoach.TeamsLiveMediaWorker.Configuration;

namespace WaiCoach.TeamsLiveMediaWorker.Services;

/// <summary>
/// Azure Speech TTS to 16 kHz 16-bit mono PCM. Does not send audio to Teams (Phase 7).
/// </summary>
public sealed class TextToSpeechService
{
    private readonly AzureSpeechOptions _speech;
    private readonly IHostEnvironment _environment;
    private readonly ILogger<TextToSpeechService> _logger;

    public TextToSpeechService(
        IOptions<AzureSpeechOptions> speech,
        IHostEnvironment environment,
        ILogger<TextToSpeechService> logger)
    {
        _speech = speech.Value;
        _environment = environment;
        _logger = logger;
    }

    public bool IsConfigured =>
        !string.IsNullOrWhiteSpace(_speech.SubscriptionKey)
        && !string.IsNullOrWhiteSpace(_speech.Region);

    public async Task<byte[]?> SynthesizePcmAsync(string text, CancellationToken cancellationToken = default)
    {
        if (!IsConfigured)
        {
            _logger.LogWarning("Azure Speech is not configured; skipping TTS.");
            return null;
        }

        if (string.IsNullOrWhiteSpace(text))
        {
            return null;
        }

        var config = SpeechConfig.FromSubscription(_speech.SubscriptionKey, _speech.Region);
        config.SpeechSynthesisVoiceName = string.IsNullOrWhiteSpace(_speech.VoiceName)
            ? "en-US-JennyNeural"
            : _speech.VoiceName;
        config.SetSpeechSynthesisOutputFormat(SpeechSynthesisOutputFormat.Raw16Khz16BitMonoPcm);

        using var synthesizer = new SpeechSynthesizer(config, null);
        cancellationToken.ThrowIfCancellationRequested();
        using var result = await synthesizer.SpeakTextAsync(text.Trim()).ConfigureAwait(false);
        if (result.Reason != ResultReason.SynthesizingAudioCompleted || result.AudioData is not { Length: > 0 })
        {
            _logger.LogWarning("TTS failed. Reason={Reason}", result.Reason);
            return null;
        }

        _logger.LogInformation("Phase 6 TTS produced {Bytes} bytes of 16 kHz PCM.", result.AudioData.Length);
        return result.AudioData;
    }

    public string WriteWavFile(byte[] pcm, int sampleRate = 16000, string fileName = "phase6.wav")
    {
        var directory = Path.Combine(_environment.ContentRootPath, "tts-output");
        Directory.CreateDirectory(directory);
        var path = Path.Combine(directory, fileName);
        File.WriteAllBytes(path, WrapWav(pcm, sampleRate));
        _logger.LogInformation("TTS WAV written to {Path}", path);
        return path;
    }

    private static byte[] WrapWav(byte[] pcm, int sampleRate)
    {
        const short channels = 1;
        const short bitsPerSample = 16;
        var byteRate = sampleRate * channels * bitsPerSample / 8;
        var blockAlign = (short)(channels * bitsPerSample / 8);
        var header = new byte[44];
        System.Text.Encoding.ASCII.GetBytes("RIFF").CopyTo(header, 0);
        BitConverter.GetBytes(36 + pcm.Length).CopyTo(header, 4);
        System.Text.Encoding.ASCII.GetBytes("WAVE").CopyTo(header, 8);
        System.Text.Encoding.ASCII.GetBytes("fmt ").CopyTo(header, 12);
        BitConverter.GetBytes(16).CopyTo(header, 16);
        BitConverter.GetBytes((short)1).CopyTo(header, 20);
        BitConverter.GetBytes(channels).CopyTo(header, 22);
        BitConverter.GetBytes(sampleRate).CopyTo(header, 24);
        BitConverter.GetBytes(byteRate).CopyTo(header, 28);
        BitConverter.GetBytes(blockAlign).CopyTo(header, 32);
        BitConverter.GetBytes(bitsPerSample).CopyTo(header, 34);
        System.Text.Encoding.ASCII.GetBytes("data").CopyTo(header, 36);
        BitConverter.GetBytes(pcm.Length).CopyTo(header, 40);

        var wav = new byte[44 + pcm.Length];
        Buffer.BlockCopy(header, 0, wav, 0, 44);
        Buffer.BlockCopy(pcm, 0, wav, 44, pcm.Length);
        return wav;
    }
}
