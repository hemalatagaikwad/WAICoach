using System.Collections.Concurrent;
using Microsoft.CognitiveServices.Speech;
using Microsoft.CognitiveServices.Speech.Audio;
using Microsoft.Extensions.Options;
using WaiCoach.TeamsLiveMediaWorker.Configuration;

namespace WaiCoach.TeamsLiveMediaWorker.Services;

/// <summary>
/// Azure Speech TTS to 16 kHz 16-bit mono PCM for the Teams media socket.
/// </summary>
public sealed class TextToSpeechService : ITextToSpeechService
{
    private readonly AzureSpeechOptions _speech;
    private readonly IHostEnvironment _environment;
    private readonly ILogger<TextToSpeechService> _logger;
    private readonly ConcurrentDictionary<string, Task<byte[]?>> _prefetched = new(StringComparer.Ordinal);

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

    public Task PrefetchAsync(string text, string? voiceName = null)
    {
        if (!IsConfigured || string.IsNullOrWhiteSpace(text))
        {
            return Task.CompletedTask;
        }

        var trimmed = text.Trim();
        _prefetched.GetOrAdd(PrefetchKey(trimmed, voiceName), _ => SynthesizePrefetchAsync(trimmed, voiceName));
        _logger.LogInformation("Prefetching opening audio ({Length} chars).", trimmed.Length);
        return Task.CompletedTask;
    }

    public async Task SynthesizeStreamingAsync(
        string text,
        Action<byte[]> onPcmChunk,
        CancellationToken cancellationToken = default,
        string? voiceName = null)
    {
        ArgumentNullException.ThrowIfNull(onPcmChunk);

        if (!IsConfigured)
        {
            _logger.LogWarning("Azure Speech is not configured; skipping TTS.");
            return;
        }

        if (string.IsNullOrWhiteSpace(text))
        {
            return;
        }

        if (_prefetched.TryRemove(PrefetchKey(text.Trim(), voiceName), out var prefetched))
        {
            var prefetchedPcm = await prefetched.WaitAsync(cancellationToken).ConfigureAwait(false);
            if (prefetchedPcm is { Length: > 0 })
            {
                _logger.LogInformation("Playing prefetched audio ({Bytes} bytes).", prefetchedPcm.Length);
                onPcmChunk(prefetchedPcm);
                return;
            }
        }

        try
        {
            await SynthesizeWithPushStreamAsync(text.Trim(), onPcmChunk, cancellationToken, voiceName)
                .ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Streaming TTS failed; falling back to buffered synthesis.");
            var pcm = await SynthesizePcmAsync(text, cancellationToken, voiceName).ConfigureAwait(false);
            if (pcm is { Length: > 0 })
            {
                onPcmChunk(pcm);
            }
        }
    }

    public async Task<byte[]?> SynthesizePcmAsync(
        string text,
        CancellationToken cancellationToken = default,
        string? voiceName = null)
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

        var config = CreateSynthesisConfig(voiceName);
        using var synthesizer = new SpeechSynthesizer(config, null);
        cancellationToken.ThrowIfCancellationRequested();
        using var result = await synthesizer.SpeakSsmlAsync(
            BuildSpeechSsml(
                text.Trim(),
                config.SpeechSynthesisVoiceName,
                _speech.Language,
                _speech.SpeechSynthesisRate)).ConfigureAwait(false);
        if (result.Reason != ResultReason.SynthesizingAudioCompleted || result.AudioData is not { Length: > 0 })
        {
            using var fallback = await synthesizer.SpeakTextAsync(text.Trim()).ConfigureAwait(false);
            if (fallback.Reason != ResultReason.SynthesizingAudioCompleted || fallback.AudioData is not { Length: > 0 })
            {
                LogSynthesisFailure(fallback);
                return null;
            }

            _logger.LogInformation("TTS produced {Bytes} bytes of 16 kHz PCM.", fallback.AudioData.Length);
            return fallback.AudioData;
        }

        _logger.LogInformation("TTS produced {Bytes} bytes of 16 kHz PCM.", result.AudioData.Length);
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

    private async Task<byte[]?> SynthesizePrefetchAsync(string text, string? voiceName)
    {
        try
        {
            return await SynthesizePcmAsync(text, CancellationToken.None, voiceName).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Opening audio prefetch failed. The line will be synthesized when it is spoken.");
            return null;
        }
    }

    private static string PrefetchKey(string text, string? voiceName)
        => $"{voiceName?.Trim() ?? string.Empty}\u001f{text}";

    private async Task SynthesizeWithPushStreamAsync(
        string text,
        Action<byte[]> onPcmChunk,
        CancellationToken cancellationToken,
        string? voiceName = null)
    {
        var config = CreateSynthesisConfig(voiceName);
        var callback = new StreamingTtsCallback(onPcmChunk, cancellationToken);
        using var output = AudioOutputStream.CreatePushStream(callback);
        using var audioConfig = AudioConfig.FromStreamOutput(output);
        using var synthesizer = new SpeechSynthesizer(config, audioConfig);

        using var registration = cancellationToken.Register(() =>
        {
            try
            {
                synthesizer.StopSpeakingAsync().GetAwaiter().GetResult();
            }
            catch
            {
                // Best-effort stop on cancel / disconnect.
            }
        });

        using var result = await synthesizer.SpeakSsmlAsync(
            BuildSpeechSsml(
                text,
                config.SpeechSynthesisVoiceName,
                _speech.Language,
                _speech.SpeechSynthesisRate)).ConfigureAwait(false);
        cancellationToken.ThrowIfCancellationRequested();
        if (result.Reason == ResultReason.Canceled)
        {
            LogSynthesisFailure(result);
            using var fallback = await synthesizer.SpeakTextAsync(text).ConfigureAwait(false);
            cancellationToken.ThrowIfCancellationRequested();
            if (fallback.Reason != ResultReason.SynthesizingAudioCompleted)
            {
                LogSynthesisFailure(fallback);
                throw new InvalidOperationException("Azure Speech TTS was canceled.");
            }

            return;
        }

        if (result.Reason != ResultReason.SynthesizingAudioCompleted)
        {
            LogSynthesisFailure(result);
            throw new InvalidOperationException($"Azure Speech TTS failed ({result.Reason}).");
        }
    }

    private SpeechConfig CreateSynthesisConfig(string? voiceName = null)
    {
        var config = SpeechConfig.FromSubscription(_speech.SubscriptionKey, _speech.Region);
        config.SpeechSynthesisVoiceName = ResolveVoiceName(voiceName);
        config.SetSpeechSynthesisOutputFormat(SpeechSynthesisOutputFormat.Raw16Khz16BitMonoPcm);
        return config;
    }

    private string ResolveVoiceName(string? voiceName)
    {
        if (!string.IsNullOrWhiteSpace(voiceName))
        {
            return voiceName.Trim();
        }

        return string.IsNullOrWhiteSpace(_speech.VoiceName)
            ? "en-US-JennyNeural"
            : _speech.VoiceName;
    }

    private void LogSynthesisFailure(SpeechSynthesisResult result)
    {
        if (result.Reason == ResultReason.Canceled)
        {
            var cancellation = SpeechSynthesisCancellationDetails.FromResult(result);
            _logger.LogWarning(
                "TTS failed. Reason={Reason} ErrorCode={ErrorCode}",
                cancellation.Reason,
                cancellation.ErrorCode);
            return;
        }

        _logger.LogWarning("TTS failed. Reason={Reason}", result.Reason);
    }

    internal static string BuildSpeechSsml(
        string text,
        string? voiceName,
        string? language,
        string? rate)
    {
        var lang = string.IsNullOrWhiteSpace(language) ? "en-US" : language;
        var voice = string.IsNullOrWhiteSpace(voiceName) ? "en-US-JennyNeural" : voiceName;
        var speakingRate = string.IsNullOrWhiteSpace(rate) ? "0%" : rate.Trim();
        return
            $"<speak version=\"1.0\" xmlns=\"http://www.w3.org/2001/10/synthesis\" xml:lang=\"{XmlEscape(lang)}\">" +
            $"<voice name=\"{XmlEscape(voice)}\">" +
            $"<prosody rate=\"{XmlEscape(speakingRate)}\">{XmlEscape(text)}</prosody>" +
            "</voice></speak>";
    }

    private static string XmlEscape(string value)
        => value
            .Replace("&", "&amp;", StringComparison.Ordinal)
            .Replace("<", "&lt;", StringComparison.Ordinal)
            .Replace(">", "&gt;", StringComparison.Ordinal)
            .Replace("\"", "&quot;", StringComparison.Ordinal)
            .Replace("'", "&apos;", StringComparison.Ordinal);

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

    private sealed class StreamingTtsCallback : PushAudioOutputStreamCallback
    {
        private const int SilenceThreshold = 512;
        private const int LeadInSamples = 160;

        private readonly Action<byte[]> _onChunk;
        private readonly CancellationToken _cancellationToken;
        private bool _heardVoice;

        public StreamingTtsCallback(Action<byte[]> onChunk, CancellationToken cancellationToken)
        {
            _onChunk = onChunk;
            _cancellationToken = cancellationToken;
        }

        public override uint Write(byte[] dataBuffer)
        {
            if (_cancellationToken.IsCancellationRequested || dataBuffer is not { Length: > 0 })
            {
                return 0;
            }

            var chunk = dataBuffer;
            if (!_heardVoice)
            {
                chunk = TrimLeadingQuiet(dataBuffer);
                if (chunk.Length == 0)
                {
                    return (uint)dataBuffer.Length;
                }

                _heardVoice = true;
            }

            _onChunk(chunk);
            return (uint)dataBuffer.Length;
        }

        private static byte[] TrimLeadingQuiet(byte[] pcm)
        {
            if (pcm.Length < 4 || pcm.Length % 2 != 0)
            {
                return pcm;
            }

            var samples = pcm.Length / 2;
            var start = 0;
            while (start < samples && Math.Abs(BitConverter.ToInt16(pcm, start * 2)) < SilenceThreshold)
            {
                start++;
            }

            if (start == 0)
            {
                return pcm;
            }

            if (start >= samples)
            {
                return Array.Empty<byte>();
            }

            start = Math.Max(0, start - LeadInSamples);
            var offset = start * 2;
            var trimmed = new byte[pcm.Length - offset];
            Buffer.BlockCopy(pcm, offset, trimmed, 0, trimmed.Length);
            return trimmed;
        }
    }
}
