using Microsoft.CognitiveServices.Speech;
using Microsoft.CognitiveServices.Speech.Audio;
using WaiCoach.TeamsLiveMediaWorker.Configuration;

namespace WaiCoach.TeamsLiveMediaWorker.Services;

/// <summary>
/// Copied from WaiCoach.Api StreamingSpeechSession so the worker does not reference the web project.
/// </summary>
public sealed class StreamingSpeechSession : ISpeechSession
{
    private readonly PushAudioInputStream _pushStream;
    private readonly SpeechRecognizer _recognizer;
    private readonly ILogger _logger;
    private readonly TaskCompletionSource _sessionStopped = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private int _started;
    private int _closed;

    public event Action<string>? SpeechRecognized;

    public event Action<string>? SpeechRecognizing;

    public event Action<string>? RecognitionError;

    public bool IsPlaying { get; set; }

    public StreamingSpeechSession(
        AzureSpeechOptions options,
        ILogger logger,
        uint sampleRate = 16000,
        int? segmentationSilenceTimeoutMs = null)
    {
        _logger = logger;
        var config = SpeechConfig.FromSubscription(options.SubscriptionKey, options.Region);
        config.SpeechRecognitionLanguage = options.Language;
        var silenceMs = Math.Clamp(segmentationSilenceTimeoutMs ?? options.SegmentationSilenceTimeoutMs, 100, 5000);
        config.SetProperty(PropertyId.Speech_SegmentationSilenceTimeoutMs, silenceMs.ToString());

        var format = AudioStreamFormat.GetWaveFormatPCM(sampleRate, 16, 1);
        _pushStream = AudioInputStream.CreatePushStream(format);
        var audioConfig = AudioConfig.FromStreamInput(_pushStream);
        _recognizer = new SpeechRecognizer(config, audioConfig);

        _recognizer.Recognizing += (_, e) =>
        {
            if (IsPlaying || e.Result.Reason != ResultReason.RecognizingSpeech)
            {
                return;
            }

            var text = e.Result.Text?.Trim();
            if (!string.IsNullOrWhiteSpace(text))
            {
                SpeechRecognizing?.Invoke(text);
            }
        };

        _recognizer.Recognized += (_, e) =>
        {
            if (IsPlaying)
            {
                return;
            }

            if (e.Result.Reason == ResultReason.NoMatch)
            {
                _logger.LogDebug("STT silence / no-match.");
                return;
            }

            if (e.Result.Reason != ResultReason.RecognizedSpeech)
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
                var details = string.IsNullOrWhiteSpace(e.ErrorDetails)
                    ? e.ErrorCode.ToString()
                    : e.ErrorDetails;
                _logger.LogWarning("Speech recognition canceled: {Details}", details);
                RecognitionError?.Invoke(details);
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
        if (pcm is not { Length: > 0 } || Volatile.Read(ref _closed) == 1)
        {
            return;
        }

        if (pcm.Length % 2 != 0)
        {
            _logger.LogDebug("Ignoring malformed PCM frame of {Bytes} bytes (odd length).", pcm.Length);
            return;
        }

        try
        {
            _pushStream.Write(pcm);
        }
        catch (ObjectDisposedException)
        {
        }
        catch (InvalidOperationException ex)
        {
            _logger.LogDebug(ex, "STT push stream rejected audio (session already closed).");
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
        if (Interlocked.Exchange(ref _closed, 1) == 1)
        {
            return;
        }

        try
        {
            _pushStream.Close();
        }
        catch (Exception ex)
        {
            _logger.LogDebug(ex, "Closing STT input failed.");
        }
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

        CloseInput();
        _recognizer.Dispose();
        _pushStream.Dispose();
    }
}
