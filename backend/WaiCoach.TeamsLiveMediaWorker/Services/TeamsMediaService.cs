using System.Runtime.InteropServices;
using Microsoft.Skype.Bots.Media;
using WaiCoach.TeamsLiveMediaWorker.Models;

namespace WaiCoach.TeamsLiveMediaWorker.Services;

public sealed class TeamsMediaService : ITeamsAudioTransport
{
    private readonly ILogger<TeamsMediaService> _logger;
    private readonly TaskCompletionSource _sendReady = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly IncomingVideoSubscriptionCoordinator _videoSubscriptions = new();
    private readonly object _videoGate = new();
    private IAudioSocket? _audioSocket;
    private IVideoSocket? _videoSocket;
    private IVideoSocket? _outgoingVideoSocket;
    private OutgoingVideoSession? _outgoingVideo;
    private IncomingVideoPipeline? _videoPipeline;
    private CancellationTokenSource? _videoPumpCts;
    private Task? _videoPump;
    private Action<byte[]>? _incomingPcm;
    private const int OutgoingLevelHoldMs = 120;
    private int _isPlaying;
    private int _outgoingLevelPermille;
    private long _lastOutgoingLevelTick;
    private int _receivedFrames;
    private int _videoReceiveActive;
    private int _learnerCameraOn;
    private long _videoFramesReceived;
    private string? _learnerCameraParticipantId;
    private string _portraitStyle = "neutral";
    private string? _subscribedParticipantId;

    public TeamsMediaService(ILogger<TeamsMediaService> logger)
    {
        _logger = logger;
    }

    public bool HasLiveSocket => _audioSocket is not null;

    public bool IsConnected => _audioSocket is not null;

    public bool HasVideoSocket => _videoSocket is not null;

    public bool HasOutgoingVideoSocket => _outgoingVideoSocket is not null;

    public bool IsVideoSendActive => _outgoingVideo?.IsSendActive == true;

    public int OutgoingVideoSentCount => _outgoingVideo?.SentCount ?? 0;

    public bool IsVideoReceiveActive => Volatile.Read(ref _videoReceiveActive) == 1;

    public bool LearnerCameraOn => Volatile.Read(ref _learnerCameraOn) == 1;

    public int VideoFramesReceived => (int)Math.Min(int.MaxValue, Volatile.Read(ref _videoFramesReceived));

    public string? LearnerCameraParticipantId => _learnerCameraParticipantId;

    public string CoachPortraitStyle => _outgoingVideo?.Controller.PortraitStyle ?? _portraitStyle;

    public bool CoachSpeaking => IsPlaying;

    /// <summary>
    /// RMS (0..1) of the PCM frame most recently sent to Teams; 0 once nothing was sent for a few frames.
    /// </summary>
    public double CoachMouthLevel
    {
        get
        {
            var age = Environment.TickCount64 - Volatile.Read(ref _lastOutgoingLevelTick);
            return age > OutgoingLevelHoldMs ? 0 : Volatile.Read(ref _outgoingLevelPermille) / 1000.0;
        }
    }

    internal static double PcmRms(ReadOnlySpan<byte> pcm16)
    {
        var samples = pcm16.Length / 2;
        if (samples == 0)
        {
            return 0;
        }

        double sum = 0;
        for (var i = 0; i < samples; i++)
        {
            var s = (short)(pcm16[i * 2] | (pcm16[i * 2 + 1] << 8)) / 32768.0;
            sum += s * s;
        }

        return Math.Sqrt(sum / samples);
    }

    private void NoteOutgoingLevel(byte[] pcmFrame)
    {
        var permille = (int)Math.Round(Math.Min(1, PcmRms(pcmFrame)) * 1000);
        Volatile.Write(ref _outgoingLevelPermille, permille);
        Volatile.Write(ref _lastOutgoingLevelTick, Environment.TickCount64);
    }

    public IncomingVideoPipeline? VideoPipeline => _videoPipeline;

    public IncomingVideoSubscriptionCoordinator VideoSubscriptions => _videoSubscriptions;

    public bool IsPlaying
    {
        get => Volatile.Read(ref _isPlaying) == 1;
        set => Volatile.Write(ref _isPlaying, value ? 1 : 0);
    }

    public void NoteLearnerCamera(bool on, string? participantId)
    {
        Volatile.Write(ref _learnerCameraOn, on ? 1 : 0);
        _learnerCameraParticipantId = on ? participantId : null;
    }

    public void SetCoachPortraitStyle(string? personaGender)
    {
        var style = CoachPortraitPattern.StyleName(personaGender);
        _portraitStyle = style;
        _outgoingVideo?.Controller.SetPortraitStyle(personaGender);
        _logger.LogInformation("Coach portrait style set to {Style}.", _outgoingVideo?.Controller.PortraitStyle ?? style);
    }

    public event Action<byte[]>? PcmReceived;

    public event Action? Disconnected;

    public event Action? VideoReceiveBecameActive;

    public void Attach(IAudioSocket? socket) => Attach(socket, videoSocket: null);

    public void Attach(IAudioSocket? audioSocket, IVideoSocket? videoSocket)
        => Attach(audioSocket, videoSocket, null);

    public void Attach(IAudioSocket? audioSocket, IVideoSocket? receiveVideoSocket, IVideoSocket? sendVideoSocket)
    {
        AttachAudio(audioSocket);
        AttachVideo(receiveVideoSocket);
        AttachOutgoingVideo(sendVideoSocket);
    }

    public void Detach() => Attach(null, null, null);

    private void AttachAudio(IAudioSocket? audioSocket)
    {
        var previous = _audioSocket;
        if (previous is not null)
        {
            previous.AudioMediaReceived -= OnAudioMediaReceived;
            previous.AudioSendStatusChanged -= OnAudioSendStatusChanged;
        }

        _audioSocket = audioSocket;
        if (_audioSocket is not null)
        {
            _audioSocket.AudioMediaReceived += OnAudioMediaReceived;
            _audioSocket.AudioSendStatusChanged += OnAudioSendStatusChanged;
            _logger.LogInformation("Media socket connected (Pcm16K send/recv).");
        }
        else if (previous is not null)
        {
            _logger.LogInformation("Media socket disconnected.");
            try
            {
                Disconnected?.Invoke();
            }
            catch (Exception ex)
            {
                _logger.LogDebug(ex, "Media disconnect handler failed.");
            }
        }
        else
        {
            _logger.LogInformation("No Teams audio socket attached.");
        }
    }

    public void SetIncomingHandler(Action<byte[]>? handler) => _incomingPcm = handler;

    public Task WaitUntilSendReadyAsync(CancellationToken cancellationToken)
    {
        if (_audioSocket is null)
        {
            return Task.CompletedTask;
        }

        return _sendReady.Task.WaitAsync(TimeSpan.FromSeconds(45), cancellationToken);
    }

    public bool TrySendFrame(byte[] pcmFrame, long timestamp)
    {
        var socket = _audioSocket;
        if (socket is null || pcmFrame is not { Length: > 0 })
        {
            return false;
        }

        if (pcmFrame.Length % 2 != 0)
        {
            _logger.LogWarning("Refusing to send malformed PCM frame of {Bytes} bytes.", pcmFrame.Length);
            return false;
        }

        try
        {
            using var buffer = new PcmAudioSendBuffer(pcmFrame, timestamp);
            socket.Send(buffer);
            NoteOutgoingLevel(pcmFrame);
            return true;
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to send audio to Teams.");
            return false;
        }
    }

    public async Task SendPcmAsync(byte[] pcm, int frameDurationMs, CancellationToken cancellationToken = default)
    {
        if (_audioSocket is null)
        {
            _logger.LogWarning(
                "Skipped sending TTS to Teams because live media is off or the socket is not attached. Set EnableLiveTeamsMedia=true with cert/FQDN/media ports on a Windows x64 host.");
            return;
        }

        IsPlaying = true;
        try
        {
            await WaitUntilSendReadyAsync(cancellationToken).ConfigureAwait(false);
            var frameBytes = 16000 * 2 * Math.Max(10, frameDurationMs) / 1000;
            long timestamp = DateTime.UtcNow.Ticks;
            var offset = 0;
            var sent = 0;
            while (offset < pcm.Length)
            {
                cancellationToken.ThrowIfCancellationRequested();
                var length = Math.Min(frameBytes, pcm.Length - offset);
                var slice = new byte[frameBytes];
                Buffer.BlockCopy(pcm, offset, slice, 0, length);
                if (!TrySendFrame(slice, timestamp))
                {
                    break;
                }

                timestamp += frameDurationMs * 10_000L;
                offset += length;
                sent++;
                await Task.Delay(frameDurationMs, cancellationToken).ConfigureAwait(false);
            }

            _logger.LogInformation("Audio sent to Teams. frames={Frames}", sent);
        }
        finally
        {
            IsPlaying = false;
        }
    }

    public void ApplyVideoSubscription(VideoSubscriptionChange change)
    {
        try
        {
            switch (change.Action)
            {
                case VideoSubscriptionAction.None:
                    return;
                case VideoSubscriptionAction.Unsubscribe:
                    UnsubscribeVideo(change.ParticipantId, "roster");
                    return;
                case VideoSubscriptionAction.Replace:
                    UnsubscribeVideo(_subscribedParticipantId, "replace");
                    TrySubscribeVideo(change.MediaSourceId, change.ParticipantId);
                    return;
                case VideoSubscriptionAction.Subscribe:
                    TrySubscribeVideo(change.MediaSourceId, change.ParticipantId);
                    return;
            }
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Incoming video subscription failed; audio continues.");
        }
    }

    public bool TrySubscribeVideo(uint mediaSourceId, string? participantId)
    {
        lock (_videoGate)
        {
            var socket = _videoSocket;
            if (socket is null)
            {
                _logger.LogDebug("Skipping video subscribe; video socket is not attached.");
                return false;
            }

            if (!IsVideoReceiveActive)
            {
                _logger.LogInformation(
                    "Video socket is not active yet; will subscribe when receive status is Active. participantId={ParticipantId} mediaSourceId={MediaSourceId}",
                    participantId,
                    mediaSourceId);
                return false;
            }

            try
            {
                socket.Subscribe(VideoResolution.HD720p, mediaSourceId);
                _subscribedParticipantId = participantId;
                _logger.LogInformation(
                    "Participant subscribed. participantId={ParticipantId} mediaSourceId={MediaSourceId} preferredResolution={Resolution}",
                    participantId,
                    mediaSourceId,
                    VideoResolution.HD720p);
                return true;
            }
            catch (Exception ex)
            {
                _logger.LogWarning(
                    ex,
                    "Participant video subscribe failed; audio continues. participantId={ParticipantId} mediaSourceId={MediaSourceId}",
                    participantId,
                    mediaSourceId);
                return false;
            }
        }
    }

    public void UnsubscribeVideo(string? participantId, string reason)
    {
        lock (_videoGate)
        {
            var socket = _videoSocket;
            if (socket is null)
            {
                _subscribedParticipantId = null;
                return;
            }

            try
            {
                socket.Unsubscribe();
                _logger.LogInformation(
                    "Participant unsubscribed. participantId={ParticipantId} reason={Reason}",
                    participantId ?? _subscribedParticipantId,
                    reason);
            }
            catch (Exception ex)
            {
                _logger.LogDebug(ex, "Video unsubscribe failed; audio continues.");
            }
            finally
            {
                _subscribedParticipantId = null;
            }
        }
    }

    private void AttachVideo(IVideoSocket? videoSocket)
    {
        try
        {
            StopVideoPump();
            var previous = _videoSocket;
            if (previous is not null)
            {
                previous.VideoMediaReceived -= OnVideoMediaReceived;
                previous.VideoReceiveStatusChanged -= OnVideoReceiveStatusChanged;
                previous.MediaStreamFailure -= OnVideoMediaStreamFailure;
                try
                {
                    previous.Unsubscribe();
                }
                catch (Exception ex)
                {
                    _logger.LogDebug(ex, "Video unsubscribe during detach failed.");
                }
            }

            Volatile.Write(ref _videoReceiveActive, 0);
            Volatile.Write(ref _learnerCameraOn, 0);
            _learnerCameraParticipantId = null;
            _subscribedParticipantId = null;
            _videoSubscriptions.Reset();
            _videoSocket = videoSocket;

            if (_videoSocket is null)
            {
                if (previous is not null)
                {
                    _logger.LogInformation("Video socket disconnected.");
                }

                return;
            }

            _videoSocket.VideoMediaReceived += OnVideoMediaReceived;
            _videoSocket.VideoReceiveStatusChanged += OnVideoReceiveStatusChanged;
            _videoSocket.MediaStreamFailure += OnVideoMediaStreamFailure;
            _logger.LogInformation(
                "Video socket created. socketId={SocketId} direction=Recvonly color=NV12 mediaType=Video",
                _videoSocket.SocketId);

            _videoPipeline = new IncomingVideoPipeline(_logger);
            _videoPumpCts = new CancellationTokenSource();
            var ct = _videoPumpCts.Token;
            var pipeline = _videoPipeline;
            _videoPump = Task.Run(() => pipeline.RunAsync(ct), ct);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Incoming video socket attach failed; audio continues.");
            _videoSocket = null;
        }
    }

    private static bool TryCreateOutgoingEncoder(ILogger logger, out IH264Encoder encoder)
    {
        if (WindowsMediaFoundationH264Encoder.TryCreate(logger, out encoder) && encoder.IsAvailable)
        {
            return true;
        }

        encoder.Dispose();
        return OpenH264Encoder.TryCreate(logger, out encoder);
    }

    private void AttachOutgoingVideo(IVideoSocket? sendVideoSocket)
    {
        try
        {
            _outgoingVideo?.Dispose();
            _outgoingVideo = null;
            _outgoingVideoSocket = sendVideoSocket;
            if (sendVideoSocket is null)
            {
                return;
            }

            if (!TryCreateOutgoingEncoder(_logger, out var encoder) || !encoder.IsAvailable)
            {
                encoder.Dispose();
                _logger.LogWarning(
                    "Outgoing H.264 encoder is unavailable; the send socket will stay silent and audio continues.");
                return;
            }

            _outgoingVideo = new OutgoingVideoSession(encoder, _logger, isSpeaking: () => IsPlaying, mouthLevel: () => CoachMouthLevel);
            _outgoingVideo.Controller.SetPortraitStyle(_portraitStyle);
            _outgoingVideo.Attach(sendVideoSocket);
            _logger.LogInformation(
                "Outgoing video socket created. socketId={SocketId} direction=Sendonly format={Format} mediaType=Video",
                sendVideoSocket.SocketId,
                OutgoingVideoSocketSettings.PrimarySendFormat);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Outgoing video socket attach failed; audio continues.");
            _outgoingVideo?.Dispose();
            _outgoingVideo = null;
            _outgoingVideoSocket = null;
        }
    }

    private void StopVideoPump()
    {
        try
        {
            _videoPipeline?.Complete();
            _videoPumpCts?.Cancel();
        }
        catch (Exception ex)
        {
            _logger.LogDebug(ex, "Stopping the incoming video pump failed.");
        }

        _videoPumpCts?.Dispose();
        _videoPumpCts = null;
        _videoPump = null;
        _videoPipeline = null;
    }

    private void OnVideoReceiveStatusChanged(object? sender, VideoReceiveStatusChangedEventArgs e)
    {
        try
        {
            var active = e.MediaReceiveStatus == MediaReceiveStatus.Active;
            Volatile.Write(ref _videoReceiveActive, active ? 1 : 0);
            if (active)
            {
                _logger.LogInformation(
                    "Video socket active. socketId={SocketId} mediaType={MediaType}",
                    e.SocketId,
                    e.MediaType);
                try
                {
                    VideoReceiveBecameActive?.Invoke();
                }
                catch (Exception ex)
                {
                    _logger.LogDebug(ex, "VideoReceiveBecameActive handler failed.");
                }
            }
            else
            {
                _logger.LogInformation(
                    "Video socket inactive; subscription is not allowed. socketId={SocketId}",
                    e.SocketId);
            }
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Video receive status handler failed; audio continues.");
        }
    }

    private void OnVideoMediaStreamFailure(object? sender, MediaStreamFailureEventArgs e)
    {
        _logger.LogWarning(
            "Incoming video stream failed; audio continues. socketId={SocketId}",
            _videoSocket?.SocketId);
    }

    private void OnVideoMediaReceived(object? sender, VideoMediaReceivedEventArgs e)
    {
        try
        {
            var format = e.Buffer.VideoFormat;
            var frame = new IncomingVideoFrame(
                Width: format?.Width ?? 0,
                Height: format?.Height ?? 0,
                ColorFormat: format?.VideoColorFormat.ToString() ?? "unknown",
                FrameRate: format?.FrameRate,
                Timestamp: e.Buffer.Timestamp,
                MediaSourceId: e.Buffer.MediaSourceId,
                SocketId: e.SocketId,
                ParticipantId: _subscribedParticipantId);
            _videoPipeline?.TryEnqueue(frame);
            Interlocked.Increment(ref _videoFramesReceived);
        }
        catch (Exception ex)
        {
            _logger.LogDebug(ex, "Incoming video frame metadata extract failed; audio continues.");
        }
        finally
        {
            try
            {
                e.Buffer.Dispose();
            }
            catch (Exception ex)
            {
                _logger.LogDebug(ex, "Disposing an incoming video buffer failed.");
            }
        }
    }

    private void OnAudioSendStatusChanged(object? sender, AudioSendStatusChangedEventArgs e)
    {
        _logger.LogInformation("Teams audio send status is {Status}.", e.MediaSendStatus);
        if (e.MediaSendStatus == MediaSendStatus.Active)
        {
            _sendReady.TrySetResult();
        }
        else if (e.MediaSendStatus == MediaSendStatus.Inactive)
        {
            _logger.LogInformation("Teams audio send became inactive.");
        }
    }

    private void OnAudioMediaReceived(object? sender, AudioMediaReceivedEventArgs e)
    {
        try
        {
            if (e.Buffer.Length <= 0)
            {
                return;
            }

            if (e.Buffer.AudioFormat != AudioFormat.Pcm16K)
            {
                var count = Interlocked.Increment(ref _receivedFrames);
                if (count == 1 || count % 250 == 0)
                {
                    _logger.LogWarning(
                        "Ignoring unsupported Teams audio format {Format}.",
                        e.Buffer.AudioFormat);
                }

                return;
            }

            var length = (int)e.Buffer.Length;
            if (length % 2 != 0)
            {
                return;
            }

            var pcm = new byte[length];
            Marshal.Copy(e.Buffer.Data, pcm, 0, length);

            try
            {
                PcmReceived?.Invoke(pcm);
            }
            catch (Exception ex)
            {
                _logger.LogDebug(ex, "Incoming PCM handler failed.");
            }

            try
            {
                _incomingPcm?.Invoke(pcm);
            }
            catch (Exception ex)
            {
                _logger.LogDebug(ex, "Legacy incoming PCM handler failed.");
            }
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Failed to copy an incoming Teams audio frame.");
        }
        finally
        {
            e.Buffer.Dispose();
        }
    }
}
