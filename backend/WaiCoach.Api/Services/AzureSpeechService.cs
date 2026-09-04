using Microsoft.CognitiveServices.Speech;
using Microsoft.CognitiveServices.Speech.Audio;
using Microsoft.Extensions.Options;
using WaiCoach.Api.Options;

namespace WaiCoach.Api.Services;

/// <summary>
/// Azure AI Speech implementation for STT and TTS.
/// Isolated from controllers and Claude/OpenRouter services.
/// </summary>
public class AzureSpeechService : ISpeechService
{
    private readonly AzureSpeechOptions _options;
    private readonly ILogger<AzureSpeechService> _logger;

    public AzureSpeechService(
        IOptions<AzureSpeechOptions> options,
        ILogger<AzureSpeechService> logger)
    {
        _options = options.Value;
        _logger = logger;
    }

    public async Task<string> SpeechToTextAsync(
        byte[] audioContent,
        string? contentType = null,
        CancellationToken cancellationToken = default)
    {
        EnsureConfigured();

        if (audioContent is null || audioContent.Length == 0)
        {
            throw new SpeechServiceException("Audio content is empty.", 400);
        }

        try
        {
            var speechConfig = CreateSpeechConfig();
            speechConfig.SpeechRecognitionLanguage = _options.Language;

            // The SDK push stream expects raw PCM samples, so a RIFF/WAVE container
            // must be unwrapped and its fmt chunk used to describe the stream.
            var (pcm, sampleRate, bitsPerSample, channels) = ExtractPcm(audioContent);

            using var streamFormat = AudioStreamFormat.GetWaveFormatPCM(sampleRate, bitsPerSample, channels);
            using var pushStream = AudioInputStream.CreatePushStream(streamFormat);
            using var audioConfig = AudioConfig.FromStreamInput(pushStream);
            using var recognizer = new SpeechRecognizer(speechConfig, audioConfig);

            pushStream.Write(pcm);
            pushStream.Close();

            var result = await recognizer.RecognizeOnceAsync().WaitAsync(cancellationToken).ConfigureAwait(false);

            switch (result.Reason)
            {
                case ResultReason.RecognizedSpeech when !string.IsNullOrWhiteSpace(result.Text):
                    return result.Text.Trim();

                case ResultReason.NoMatch:
                    _logger.LogWarning("Azure STT returned NoMatch. ContentType={ContentType}", contentType);
                    throw new SpeechServiceException(
                        "Sorry, I couldn't understand the speech. Please try again with a clearer WAV recording.",
                        400);

                case ResultReason.Canceled:
                    var cancellation = CancellationDetails.FromResult(result);
                    _logger.LogError(
                        "Azure STT canceled. Reason={Reason} ErrorCode={ErrorCode} Details={Details}",
                        cancellation.Reason,
                        cancellation.ErrorCode,
                        cancellation.ErrorDetails);

                    throw new SpeechServiceException(
                        $"Speech recognition failed: {cancellation.ErrorDetails}",
                        502);

                default:
                    throw new SpeechServiceException(
                        "Speech recognition returned an empty result.",
                        400);
            }
        }
        catch (SpeechServiceException)
        {
            throw;
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Azure Speech-to-Text failed.");
            throw new SpeechServiceException("Speech-to-Text request failed.", 502, ex);
        }
    }

    public async Task<byte[]> TextToSpeechAsync(
        string text,
        CancellationToken cancellationToken = default)
    {
        EnsureConfigured();

        if (string.IsNullOrWhiteSpace(text))
        {
            throw new SpeechServiceException("Text is required for speech synthesis.", 400);
        }

        try
        {
            var speechConfig = CreateSpeechConfig();
            speechConfig.SpeechSynthesisVoiceName = _options.VoiceName;
            speechConfig.SetSpeechSynthesisOutputFormat(SpeechSynthesisOutputFormat.Audio16Khz32KBitRateMonoMp3);

            // null audio config = do not play on local speakers; return bytes only.
            using var synthesizer = new SpeechSynthesizer(speechConfig, null);

            cancellationToken.ThrowIfCancellationRequested();
            using var result = await synthesizer.SpeakTextAsync(text.Trim()).ConfigureAwait(false);

            switch (result.Reason)
            {
                case ResultReason.SynthesizingAudioCompleted when result.AudioData is { Length: > 0 }:
                    return result.AudioData;

                case ResultReason.Canceled:
                    var cancellation = SpeechSynthesisCancellationDetails.FromResult(result);
                    _logger.LogError(
                        "Azure TTS canceled. Reason={Reason} ErrorCode={ErrorCode} Details={Details}",
                        cancellation.Reason,
                        cancellation.ErrorCode,
                        cancellation.ErrorDetails);

                    throw new SpeechServiceException(
                        $"Text-to-Speech failed: {cancellation.ErrorDetails}",
                        502);

                default:
                    throw new SpeechServiceException(
                        "Text-to-Speech returned empty audio.",
                        502);
            }
        }
        catch (SpeechServiceException)
        {
            throw;
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Azure Text-to-Speech failed.");
            throw new SpeechServiceException("Text-to-Speech request failed.", 502, ex);
        }
    }

    private void EnsureConfigured()
    {
        if (string.IsNullOrWhiteSpace(_options.SubscriptionKey) || string.IsNullOrWhiteSpace(_options.Region))
        {
            throw new SpeechServiceException(
                "Azure Speech is not configured. Set AzureSpeech:SubscriptionKey and AzureSpeech:Region via user secrets or environment variables.",
                500);
        }
    }

    private SpeechConfig CreateSpeechConfig()
    {
        return SpeechConfig.FromSubscription(_options.SubscriptionKey, _options.Region);
    }

    /// <summary>
    /// Returns raw PCM samples plus stream format. Accepts a RIFF/WAVE file or
    /// already-raw PCM (assumed 16 kHz, 16-bit, mono).
    /// </summary>
    private static (byte[] Pcm, uint SampleRate, byte BitsPerSample, byte Channels) ExtractPcm(byte[] audio)
    {
        const uint defaultSampleRate = 16000;
        const byte defaultBits = 16;
        const byte defaultChannels = 1;

        if (audio.Length < 44 || !IsRiffWave(audio))
        {
            return (audio, defaultSampleRate, defaultBits, defaultChannels);
        }

        uint sampleRate = defaultSampleRate;
        byte bitsPerSample = defaultBits;
        byte channels = defaultChannels;

        var offset = 12;
        while (offset + 8 <= audio.Length)
        {
            var chunkId = System.Text.Encoding.ASCII.GetString(audio, offset, 4);
            var chunkSize = BitConverter.ToUInt32(audio, offset + 4);
            var dataStart = offset + 8;

            if (chunkId == "fmt " && dataStart + 16 <= audio.Length)
            {
                channels = (byte)BitConverter.ToUInt16(audio, dataStart + 2);
                sampleRate = BitConverter.ToUInt32(audio, dataStart + 4);
                bitsPerSample = (byte)BitConverter.ToUInt16(audio, dataStart + 14);
            }
            else if (chunkId == "data")
            {
                var available = (uint)Math.Max(0, audio.Length - dataStart);
                var length = (int)Math.Min(chunkSize == 0 ? available : chunkSize, available);

                var pcm = new byte[length];
                Buffer.BlockCopy(audio, dataStart, pcm, 0, length);

                return (
                    pcm,
                    sampleRate == 0 ? defaultSampleRate : sampleRate,
                    bitsPerSample == 0 ? defaultBits : bitsPerSample,
                    channels == 0 ? defaultChannels : channels);
            }

            // Chunks are word-aligned.
            offset = dataStart + (int)chunkSize + ((chunkSize % 2 == 0) ? 0 : 1);
        }

        return (audio, sampleRate, bitsPerSample, channels);
    }

    private static bool IsRiffWave(byte[] audio)
        => audio[0] == (byte)'R'
           && audio[1] == (byte)'I'
           && audio[2] == (byte)'F'
           && audio[3] == (byte)'F'
           && audio[8] == (byte)'W'
           && audio[9] == (byte)'A'
           && audio[10] == (byte)'V'
           && audio[11] == (byte)'E';
}
