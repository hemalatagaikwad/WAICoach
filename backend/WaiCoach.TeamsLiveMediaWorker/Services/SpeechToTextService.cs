using System.Collections.Concurrent;
using Microsoft.Extensions.Options;
using WaiCoach.TeamsLiveMediaWorker.Configuration;
using WaiCoach.TeamsLiveMediaWorker.Models;

namespace WaiCoach.TeamsLiveMediaWorker.Services;

public sealed class SpeechToTextService
{
    public const string TestUtterance = "Hello this is WAI Coach.";

    private readonly AzureSpeechOptions _speech;
    private readonly ILogger<SpeechToTextService> _logger;
    private readonly TextToSpeechService _textToSpeech;
    private readonly ILoggerFactory _loggerFactory;

    public SpeechToTextService(
        IOptions<AzureSpeechOptions> speech,
        TextToSpeechService textToSpeech,
        ILogger<SpeechToTextService> logger,
        ILoggerFactory loggerFactory)
    {
        _speech = speech.Value;
        _textToSpeech = textToSpeech;
        _logger = logger;
        _loggerFactory = loggerFactory;
    }

    public bool IsConfigured =>
        !string.IsNullOrWhiteSpace(_speech.SubscriptionKey)
        && !string.IsNullOrWhiteSpace(_speech.Region);

    /// <summary>
    /// Builds a short spoken PCM clip so Phase 4 can prove streaming STT without a WAV file.
    /// </summary>
    public async Task<byte[]?> SynthesizeTestSpeechPcmAsync(CancellationToken cancellationToken = default)
    {
        if (!IsConfigured)
        {
            return null;
        }

        var pcm = await _textToSpeech.SynthesizePcmAsync(TestUtterance, cancellationToken);
        if (pcm is { Length: > 0 })
        {
            _logger.LogInformation(
                "Synthesized Phase 4 test utterance ({Bytes} bytes PCM) for streaming STT.",
                pcm.Length);
        }

        return pcm;
    }

    public async Task<string> TranscribeFramesAsync(
        IReadOnlyList<AudioFrame> frames,
        CancellationToken cancellationToken = default)
    {
        if (!IsConfigured)
        {
            _logger.LogWarning(
                "Azure Speech is not configured. Set AzureSpeech:SubscriptionKey and Region, or keep WaiCoach.Api appsettings.Development.local.json next to this worker.");
            return string.Empty;
        }

        if (frames.Count == 0)
        {
            return string.Empty;
        }

        var sampleRate = (uint)Math.Max(8000, frames[0].SampleRate);
        var phrases = new ConcurrentQueue<string>();
        await using var session = new StreamingSpeechSession(
            _speech,
            _loggerFactory.CreateLogger<StreamingSpeechSession>(),
            sampleRate);

        session.SpeechRecognized += text =>
        {
            phrases.Enqueue(text);
            _logger.LogInformation("Streaming STT recognized: {Text}", text);
        };

        await session.StartAsync().ConfigureAwait(false);

        foreach (var frame in frames)
        {
            cancellationToken.ThrowIfCancellationRequested();
            session.WritePcm(frame.Pcm);
        }

        session.CloseInput();
        await session.StopAsync().ConfigureAwait(false);

        try
        {
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            timeout.CancelAfter(TimeSpan.FromSeconds(8));
            await session.WaitUntilStoppedAsync(timeout.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            _logger.LogInformation("Streaming STT wait timed out after the test audio was sent.");
        }

        var transcript = string.Join(" ", phrases).Trim();
        if (string.IsNullOrWhiteSpace(transcript))
        {
            _logger.LogInformation(
                "Streaming STT returned no text. Set TeamsMedia:TestWavPath to a spoken 16 kHz WAV if synthesis was skipped.");
        }

        return transcript;
    }
}
