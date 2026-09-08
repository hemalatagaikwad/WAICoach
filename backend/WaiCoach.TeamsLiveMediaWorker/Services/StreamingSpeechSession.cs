using Microsoft.CognitiveServices.Speech;
using Microsoft.CognitiveServices.Speech.Audio;
using WaiCoach.TeamsLiveMediaWorker.Configuration;

namespace WaiCoach.TeamsLiveMediaWorker.Services;

/// <summary>
/// Copied from WaiCoach.Api StreamingSpeechSession so the worker does not reference the web project.
/// </summary>
public sealed class StreamingSpeechSession : IAsyncDisposable
{
    private readonly PushAudioInputStream _pushStream;
    private readonly SpeechRecognizer _recognizer;
    private readonly ILogger _logger;
    private readonly TaskCompletionSource _sessionStopped = new(TaskCreationOptions.RunContinuationsAsynchronously);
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

            _sessionStopped.TrySetResult();
        };

        _recognizer.SessionStopped += (_, _) => _sessionStopped.TrySetResult();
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

    public async Task StopAsync()
    {
        if (_started == 1)
        {
            await _recognizer.StopContinuousRecognitionAsync().ConfigureAwait(false);
        }
    }

    public void CloseInput()
    {
        _pushStream.Close();
    }

    public Task WaitUntilStoppedAsync(CancellationToken cancellationToken)
        => _sessionStopped.Task.WaitAsync(cancellationToken);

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
            _logger.LogDebug(ex, "Stopping speech recognizer failed.");
        }

        _recognizer.Dispose();
        _pushStream.Dispose();
    }
}
