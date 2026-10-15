using Microsoft.Graph.Communications.Calls.Media;
using Microsoft.Skype.Bots.Media;

namespace WaiCoach.TeamsLiveMediaWorker.Services;

/// <summary>
/// Owns the H.264 encoder, test-pattern controller, send-status gate, and pacing.
/// VideoFramePlayer exists in Microsoft.Skype.Bots.Media 1.27.0.2-alpha but is internal.
/// AudioVideoFramePlayer is public but would take over the audio socket and break Phase 1 PCM send.
/// Pacing therefore uses IVideoSocket.Send with MediaPlatform.GetCurrentTimestamp() (100-ns units).
/// </summary>
public sealed class OutgoingVideoSession : IOutgoingVideoSink, IDisposable
{
    public const int PrefillFrameCount = 8;

    private readonly IH264Encoder _encoder;
    private readonly OutgoingVideoController _controller;
    private readonly ILogger _logger;
    private readonly IOutgoingVideoSink? _testSink;
    private readonly object _gate = new();
    private IVideoSocket? _socket;
    private CancellationTokenSource? _sendLoopCts;
    private Task? _sendLoop;
    private int _sendActive;
    private int _pumping;
    private long _nextTimestamp;
    private bool _disposed;

    public OutgoingVideoSession(
        IH264Encoder encoder,
        ILogger logger,
        IOutgoingVideoSink? testSink = null,
        Func<bool>? isSpeaking = null,
        Func<double>? mouthLevel = null)
    {
        _encoder = encoder;
        _logger = logger;
        _testSink = testSink;
        _controller = new OutgoingVideoController(encoder, logger);
        _controller.SetSpeakingSource(isSpeaking);
        _controller.SetMouthLevelSource(mouthLevel);
    }

    public OutgoingVideoController Controller => _controller;

    public bool IsSendActive => Volatile.Read(ref _sendActive) == 1;

    public int SentCount => _controller.SentCount;

    public void Attach(IVideoSocket socket)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        lock (_gate)
        {
            DetachSocket_NoLock();
            _socket = socket;
            _socket.VideoSendStatusChanged += OnVideoSendStatusChanged;
            _socket.VideoKeyFrameNeeded += OnVideoKeyFrameNeeded;
            _socket.MediaStreamFailure += OnOutgoingVideoFailure;
            _logger.LogInformation(
                "Outgoing video socket attached. socketId={SocketId} format={Format} encoderAvailable={Available}",
                socket.SocketId,
                OutgoingVideoSocketSettings.PrimarySendFormat,
                _encoder.IsAvailable);
        }
    }

    public void HandleSendStatus(MediaSendStatus status)
    {
        if (_disposed)
        {
            return;
        }

        var active = status == MediaSendStatus.Active;
        Volatile.Write(ref _sendActive, active ? 1 : 0);
        if (active)
        {
            _controller.RequestKeyframe();
            _nextTimestamp = 0;
            if (!_encoder.IsAvailable)
            {
                _logger.LogWarning("Outgoing video send is Active but the H.264 encoder is unavailable; audio continues.");
                return;
            }

            _logger.LogInformation("Outgoing video send status is Active; starting coach portrait.");
            PumpFrames(PrefillFrameCount);
            StartSendLoopIfNeeded();
        }
        else
        {
            _logger.LogInformation("Outgoing video send status is Inactive; not sending frames.");
        }
    }

    public void HandleKeyFrameNeeded()
    {
        if (_disposed)
        {
            return;
        }

        _controller.RequestKeyframe();
        if (IsSendActive)
        {
            PumpFrames(1);
        }
    }

    public int PumpFrames(int count)
    {
        if (_disposed || !IsSendActive || !_encoder.IsAvailable)
        {
            if (!IsSendActive)
            {
                return _controller.ProduceAndSend(this, 0, count);
            }

            return 0;
        }

        if (Interlocked.CompareExchange(ref _pumping, 1, 0) != 0)
        {
            return 0;
        }

        try
        {
            var timestamp = _nextTimestamp == 0 ? GetMediaTimestamp() : _nextTimestamp;
            var sent = _controller.ProduceAndSend(this, timestamp, count);
            if (sent > 0)
            {
                _nextTimestamp = timestamp + sent * OutgoingVideoSocketSettings.TimestampStep100Ns;
            }

            return sent;
        }
        finally
        {
            Volatile.Write(ref _pumping, 0);
        }
    }

    public bool TrySend(EncodedVideoFrame frame, long timestamp)
    {
        if (!IsSendActive || _disposed)
        {
            return false;
        }

        if (_testSink is not null)
        {
            return _testSink.TrySend(frame, timestamp);
        }

        IVideoSocket? socket;
        lock (_gate)
        {
            socket = _socket;
        }

        if (socket is null)
        {
            return false;
        }

        try
        {
            var buffer = new VideoSendBuffer(
                frame.AnnexB,
                (uint)frame.AnnexB.Length,
                OutgoingVideoSocketSettings.PrimarySendFormat,
                timestamp);
            socket.Send(buffer);
            return true;
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Outgoing video send failed; audio continues.");
            return false;
        }
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        Volatile.Write(ref _sendActive, 0);
        lock (_gate)
        {
            DetachSocket_NoLock();
        }

        _encoder.Dispose();
        _logger.LogInformation("Outgoing video resources released.");
    }

    private void OnVideoSendStatusChanged(object? sender, VideoSendStatusChangedEventArgs e)
    {
        try
        {
            _logger.LogInformation(
                "Outgoing video send status is {Status}. socketId={SocketId} preferredEncoded={Preferred}",
                e.MediaSendStatus,
                e.SocketId,
                e.PreferredEncodedVideoSourceFormats);
            HandleSendStatus(e.MediaSendStatus);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Outgoing video send-status handler failed; audio continues.");
        }
    }

    private void OnVideoKeyFrameNeeded(object? sender, VideoKeyFrameNeededEventArgs e)
    {
        try
        {
            _logger.LogInformation(
                "Outgoing video keyframe needed. socketId={SocketId} formats={Formats}",
                e.SocketId,
                e.VideoFormats);
            HandleKeyFrameNeeded();
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Outgoing video keyframe handler failed; audio continues.");
        }
    }

    private void OnOutgoingVideoFailure(object? sender, MediaStreamFailureEventArgs e)
    {
        _logger.LogWarning("Outgoing video stream failed; audio continues. socketId={SocketId}", _socket?.SocketId);
        Volatile.Write(ref _sendActive, 0);
    }

    private void StartSendLoopIfNeeded()
    {
        if (_testSink is not null)
        {
            return;
        }

        lock (_gate)
        {
            if (_sendLoop is not null || !IsSendActive)
            {
                return;
            }

            _sendLoopCts = new CancellationTokenSource();
            var ct = _sendLoopCts.Token;
            _sendLoop = Task.Run(() => RunTimestampPacedLoop(ct), ct);
            _logger.LogInformation(
                "Outgoing video send loop started. clock=MediaPlatform.GetCurrentTimestamp step100ns={Step}",
                OutgoingVideoSocketSettings.TimestampStep100Ns);
        }
    }

    private void RunTimestampPacedLoop(CancellationToken cancellationToken)
    {
        try
        {
            while (!cancellationToken.IsCancellationRequested)
            {
                if (!IsSendActive)
                {
                    cancellationToken.WaitHandle.WaitOne(50);
                    continue;
                }

                var start = GetMediaTimestamp();
                PumpFrames(1);
                var due = start + OutgoingVideoSocketSettings.TimestampStep100Ns;
                var remainingTicks = due - GetMediaTimestamp();
                var remainingMs = (int)Math.Clamp(remainingTicks / 10_000, 0, 40);
                if (remainingMs > 0)
                {
                    cancellationToken.WaitHandle.WaitOne(remainingMs);
                }
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _logger.LogWarning(ex, "Outgoing video send loop failed; audio continues.");
        }
    }

    private void DetachSocket_NoLock()
    {
        try
        {
            _sendLoopCts?.Cancel();
        }
        catch
        {
            // ignore
        }

        _sendLoopCts?.Dispose();
        _sendLoopCts = null;
        _sendLoop = null;

        if (_socket is not null)
        {
            _socket.VideoSendStatusChanged -= OnVideoSendStatusChanged;
            _socket.VideoKeyFrameNeeded -= OnVideoKeyFrameNeeded;
            _socket.MediaStreamFailure -= OnOutgoingVideoFailure;
            _socket = null;
        }

        _nextTimestamp = 0;
    }

    private static long GetMediaTimestamp()
    {
        try
        {
            return MediaPlatform.GetCurrentTimestamp();
        }
        catch
        {
            return DateTime.UtcNow.Ticks;
        }
    }
}
