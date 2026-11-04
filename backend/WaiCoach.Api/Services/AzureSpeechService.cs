using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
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
    private readonly IHttpClientFactory? _httpClientFactory;

    public AzureSpeechService(
        IOptions<AzureSpeechOptions> options,
        ILogger<AzureSpeechService> logger,
        IHttpClientFactory? httpClientFactory = null)
    {
        _options = options.Value;
        _logger = logger;
        _httpClientFactory = httpClientFactory;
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
            var fast = await TryFastTranscribeAsync(audioContent, cancellationToken).ConfigureAwait(false);
            if (fast is not null)
            {
                if (string.IsNullOrWhiteSpace(fast))
                {
                    _logger.LogWarning("Fast transcription found no speech. ContentType={ContentType}", contentType);
                    throw new SpeechServiceException(
                        "Sorry, I couldn't understand the speech. Please try again with a clearer WAV recording.",
                        400);
                }

                return fast;
            }

            var speechConfig = CreateSpeechConfig();
            speechConfig.SpeechRecognitionLanguage = _options.Language;

            // The SDK push stream expects raw PCM samples, so a RIFF/WAVE container
            // must be unwrapped and its fmt chunk used to describe the stream.
            var (pcm, sampleRate, bitsPerSample, channels) = ExtractPcm(audioContent);
            if (bitsPerSample == 16 && channels == 1)
            {
                pcm = TrimPcm16Silence(pcm);
            }

            using var streamFormat = AudioStreamFormat.GetWaveFormatPCM(sampleRate, bitsPerSample, channels);
            using var pushStream = AudioInputStream.CreatePushStream(streamFormat);
            using var audioConfig = AudioConfig.FromStreamInput(pushStream);
            using var recognizer = new SpeechRecognizer(speechConfig, audioConfig);

            // Continuous recognition rather than RecognizeOnceAsync: the latter stops at the
            // first pause, so anything the speaker says after hesitating is lost.
            var segments = new List<string>();
            var stopped = new TaskCompletionSource<CancelledRecognition?>(
                TaskCreationOptions.RunContinuationsAsynchronously);

            recognizer.Recognized += (_, e) =>
            {
                if (e.Result.Reason != ResultReason.RecognizedSpeech
                    || string.IsNullOrWhiteSpace(e.Result.Text))
                {
                    return;
                }

                lock (segments)
                {
                    segments.Add(e.Result.Text.Trim());
                }
            };

            recognizer.Canceled += (_, e) => stopped.TrySetResult(
                e.Reason == CancellationReason.Error
                    ? new CancelledRecognition(e.ErrorCode.ToString(), e.ErrorDetails)
                    : null);

            recognizer.SessionStopped += (_, _) => stopped.TrySetResult(null);

            await recognizer.StartContinuousRecognitionAsync().ConfigureAwait(false);
            pushStream.Write(pcm);
            pushStream.Close();

            CancelledRecognition? failure;
            try
            {
                failure = await stopped.Task
                    .WaitAsync(RecognitionTimeout(pcm.Length, sampleRate, bitsPerSample, channels), cancellationToken)
                    .ConfigureAwait(false);
            }
            catch (TimeoutException)
            {
                _logger.LogWarning("Azure STT did not finish in time; using what was recognised so far.");
                failure = null;
            }
            finally
            {
                await recognizer.StopContinuousRecognitionAsync().ConfigureAwait(false);
            }

            string transcript;
            lock (segments)
            {
                transcript = string.Join(' ', segments).Trim();
            }

            if (!string.IsNullOrWhiteSpace(transcript))
            {
                return transcript;
            }

            if (failure is not null)
            {
                _logger.LogError(
                    "Azure STT canceled. ErrorCode={ErrorCode} Details={Details}",
                    failure.ErrorCode,
                    failure.Details);

                throw new SpeechServiceException($"Speech recognition failed: {failure.Details}", 502);
            }

            _logger.LogWarning("Azure STT found no speech. ContentType={ContentType}", contentType);
            throw new SpeechServiceException(
                "Sorry, I couldn't understand the speech. Please try again with a clearer WAV recording.",
                400);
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

    public Task<byte[]> TextToSpeechAsync(
        string text,
        CancellationToken cancellationToken = default,
        string? voiceName = null)
        => SynthesizeAsync(text, SpeechSynthesisOutputFormat.Audio16Khz32KBitRateMonoMp3, cancellationToken, voiceName);

    public Task<byte[]> TextToSpeechWavAsync(
        string text,
        CancellationToken cancellationToken = default,
        string? voiceName = null)
        => SynthesizeAsync(
            text,
            SpeechSynthesisOutputFormat.Riff16Khz16BitMonoPcm,
            cancellationToken,
            voiceName);

    private async Task<byte[]> SynthesizeAsync(
        string text,
        SpeechSynthesisOutputFormat format,
        CancellationToken cancellationToken,
        string? voiceName = null)
    {
        EnsureConfigured();

        if (string.IsNullOrWhiteSpace(text))
        {
            throw new SpeechServiceException("Text is required for speech synthesis.", 400);
        }

        try
        {
            var speechConfig = CreateSpeechConfig();
            speechConfig.SpeechSynthesisVoiceName = ResolveVoiceName(voiceName);
            speechConfig.SetSpeechSynthesisOutputFormat(format);

            using var synthesizer = new SpeechSynthesizer(speechConfig, null);
            cancellationToken.ThrowIfCancellationRequested();
            var spoken = text.Trim();
            var effectiveVoice = ResolveVoiceName(voiceName);
            using var result = await SpeakAsync(synthesizer, spoken, effectiveVoice).ConfigureAwait(false);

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

    private string ResolveVoiceName(string? voiceName)
        => string.IsNullOrWhiteSpace(voiceName) ? _options.VoiceName : voiceName.Trim();

    private async Task<SpeechSynthesisResult> SpeakAsync(
        SpeechSynthesizer synthesizer,
        string spoken,
        string voiceName)
    {
        var ssml = await synthesizer
            .SpeakSsmlAsync(BuildSpeechSsml(
                spoken,
                voiceName,
                _options.Language,
                _options.SpeechSynthesisRate))
            .ConfigureAwait(false);

        if (ssml.Reason == ResultReason.SynthesizingAudioCompleted && ssml.AudioData is { Length: > 0 })
        {
            return ssml;
        }

        _logger.LogWarning("SSML TTS failed ({Reason}); falling back to plain text.", ssml.Reason);
        ssml.Dispose();
        return await synthesizer.SpeakTextAsync(spoken).ConfigureAwait(false);
    }

    private sealed record CancelledRecognition(string ErrorCode, string Details);

    /// <summary>
    /// Recognition streams faster than real time, so the audio length plus a fixed allowance
    /// is generous. The cap only exists so a stalled session cannot block a call turn.
    /// </summary>
    private static TimeSpan RecognitionTimeout(
        int pcmBytes,
        uint sampleRate,
        byte bitsPerSample,
        byte channels)
    {
        var bytesPerSecond = sampleRate * channels * Math.Max(1, bitsPerSample / 8);
        var audioSeconds = bytesPerSecond == 0 ? 0 : pcmBytes / (double)bytesPerSecond;
        return TimeSpan.FromSeconds(Math.Min(audioSeconds + 8, 90));
    }

    internal static string BuildSpeechSsml(string text, string voiceName, string language, string? rate)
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

    internal static byte[] TrimPcm16Silence(byte[] pcm, int absThreshold = 512, int padSamples = 1600)
    {
        if (pcm.Length < 4 || pcm.Length % 2 != 0)
        {
            return pcm;
        }

        var samples = pcm.Length / 2;
        var start = 0;
        var end = samples - 1;

        while (start < samples && Math.Abs(BitConverter.ToInt16(pcm, start * 2)) < absThreshold)
        {
            start++;
        }

        while (end > start && Math.Abs(BitConverter.ToInt16(pcm, end * 2)) < absThreshold)
        {
            end--;
        }

        if (start == 0 && end == samples - 1)
        {
            return pcm;
        }

        if (start >= end)
        {
            return pcm;
        }

        start = Math.Max(0, start - padSamples);
        end = Math.Min(samples - 1, end + padSamples);
        var count = (end - start + 1) * 2;
        var trimmed = new byte[count];
        Buffer.BlockCopy(pcm, start * 2, trimmed, 0, count);
        return trimmed;
    }

    private static string XmlEscape(string value)
        => value
            .Replace("&", "&amp;")
            .Replace("<", "&lt;")
            .Replace(">", "&gt;")
            .Replace("\"", "&quot;")
            .Replace("'", "&apos;");

    /// <summary>
    /// Short-audio transcription returns in about a second. The speech SDK path
    /// opens a new recognition session per turn and was adding several seconds
    /// before the coach could answer.
    /// </summary>
    private async Task<string?> TryFastTranscribeAsync(byte[] audio, CancellationToken cancellationToken)
    {
        if (_httpClientFactory is null || audio.Length < 44 || audio.Length > 2_000_000 || !IsRiffWave(audio))
        {
            return null;
        }

        try
        {
            var client = _httpClientFactory.CreateClient("AzureSpeech");
            var region = string.IsNullOrWhiteSpace(_options.Region) ? "eastus" : _options.Region.Trim();
            var locale = string.IsNullOrWhiteSpace(_options.Language) ? "en-US" : _options.Language.Trim();
            var url =
                $"https://{region}.api.cognitive.microsoft.com/speechtotext/transcriptions:transcribe?api-version=2024-11-15";

            using var body = new MultipartFormDataContent();
            var audioContent = new ByteArrayContent(audio);
            audioContent.Headers.ContentType = new MediaTypeHeaderValue("audio/wav");
            body.Add(audioContent, "audio", "turn.wav");
            var definition = new StringContent(
                JsonSerializer.Serialize(new { locales = new[] { locale } }),
                Encoding.UTF8,
                "application/json");
            body.Add(definition, "definition");

            using var request = new HttpRequestMessage(HttpMethod.Post, url) { Content = body };
            request.Headers.TryAddWithoutValidation("Ocp-Apim-Subscription-Key", _options.SubscriptionKey);

            using var response = await client.SendAsync(request, cancellationToken).ConfigureAwait(false);
            var json = await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
            if (!response.IsSuccessStatusCode)
            {
                _logger.LogWarning(
                    "Fast transcription failed. Status={Status} Body={Body}",
                    (int)response.StatusCode,
                    json.Length > 300 ? json[..300] : json);
                return null;
            }

            var text = ReadFastTranscript(json);
            if (text is null)
            {
                return null;
            }

            _logger.LogInformation("Fast transcription finished ({Chars} chars).", text.Length);
            return text;
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !cancellationToken.IsCancellationRequested)
        {
            _logger.LogWarning(ex, "Fast transcription failed; falling back to the speech SDK.");
            return null;
        }
    }

    internal static string? ReadFastTranscript(string json)
    {
        using var document = JsonDocument.Parse(json);
        if (!document.RootElement.TryGetProperty("combinedPhrases", out var phrases)
            || phrases.ValueKind != JsonValueKind.Array)
        {
            return null;
        }

        foreach (var phrase in phrases.EnumerateArray())
        {
            if (phrase.TryGetProperty("text", out var text)
                && text.ValueKind == JsonValueKind.String
                && !string.IsNullOrWhiteSpace(text.GetString()))
            {
                return text.GetString()!.Trim();
            }
        }

        return string.Empty;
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
        var config = SpeechConfig.FromSubscription(_options.SubscriptionKey, _options.Region);
        config.SetProperty(
            PropertyId.Speech_SegmentationSilenceTimeoutMs,
            Math.Clamp(_options.SegmentationSilenceTimeoutMs, 100, 5000).ToString());
        return config;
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
