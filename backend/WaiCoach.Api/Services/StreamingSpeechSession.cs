using Microsoft.CognitiveServices.Speech;
using Microsoft.CognitiveServices.Speech.Audio;
using WaiCoach.Api.Options;

namespace WaiCoach.Api.Services;

public sealed class StreamingSpeechSession : IAsyncDisposable
{
    private readonly PushAudioInputStream _pushStream;
    private readonly SpeechRecognizer _recognizer;
    private readonly ILogger _logger;
    private int _started;

    public event Action<string>? SpeechRecognized;

    public bool IsPlaying { get; set; }

    public StreamingSpeechSession(AzureSpeechOptions options, ILogger logger, uint sampleRate = 16000)
    {
        _logger = logger;
        var config = SpeechConfig.FromSubscription(options.SubscriptionKey, options.Region);
        config.SpeechRecognitionLanguage = options.Language;

        var format = AudioStreamFormat.GetWaveFormatPCM(sampleRate, 16, 1);
        _pushStream = AudioInputStream.CreatePushStream(format);
        var audioConfig = AudioConfig.FromStreamInput(_pushStream);
        _recognizer = new SpeechRecognizer(config, audioConfig);

        _recognizer.Recognized += (_, e) =>
        {
            if (IsPlaying || e.Result.Reason != ResultReason.RecognizedSpeech)
            {
                return;
            }

            var text = e.Result.Text?.Trim();
            if (!string.IsNullOrWhiteSpace(text))
            {
                SpeechRecognized?.Invoke(text);
            }
        };

        _recognizer.Canceled += (_, e) =>
        {
            if (e.Reason == CancellationReason.Error)
            {
                _logger.LogWarning("Call STT canceled: {Details}", e.ErrorDetails);
            }
        };
    }

    public async Task StartAsync()
    {
        if (Interlocked.Exchange(ref _started, 1) == 1)
        {
            return;
        }

        await _recognizer.StartContinuousRecognitionAsync().ConfigureAwait(false);
    }

    public void WritePcm(byte[] pcm)
    {
        if (pcm is { Length: > 0 })
        {
            _pushStream.Write(pcm);
        }
    }

    public async ValueTask DisposeAsync()
    {
        try
        {
            if (_started == 1)
            {
                await _recognizer.StopContinuousRecognitionAsync().ConfigureAwait(false);
            }
        }
        catch (Exception ex)
        {
            _logger.LogDebug(ex, "Stopping call speech recognizer failed.");
        }

        _recognizer.Dispose();
        _pushStream.Dispose();
    }
}
