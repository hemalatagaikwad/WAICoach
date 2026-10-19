namespace WaiCoach.TeamsLiveMediaWorker.Services;

public interface IOutgoingVideoSink
{
    bool IsSendActive { get; }

    bool TrySend(EncodedVideoFrame frame, long timestamp);
}

/// <summary>
/// Generates the same color-bar video as main, encodes H.264, and only sends while the sink is Active.
/// GOP: 30 frames (1s at 30fps). First frame and VideoKeyFrameNeeded force an IDR.
/// </summary>
public sealed class OutgoingVideoController
{
    private readonly IH264Encoder _encoder;
    private readonly ColorBarTestPattern _pattern = new();
    private readonly ILogger _logger;
    private int _forceKeyFrame = 1;
    private int _sent;
    private int _skippedInactive;
    private int _encodeFailures;

    public OutgoingVideoController(IH264Encoder encoder, ILogger logger)
    {
        _encoder = encoder;
        _logger = logger;
    }

    public string PortraitStyle => "color bars";

    public void SetSpeakingSource(Func<bool>? isSpeaking) => _ = isSpeaking;

    /// <summary>Ignored. The meeting icon has no face.</summary>
    public void SetMouthLevelSource(Func<double>? mouthLevel) => _ = mouthLevel;

    public void SetPortraitStyle(string? personaGender) => _ = personaGender;

    public int SentCount => Volatile.Read(ref _sent);

    public int SkippedWhileInactive => Volatile.Read(ref _skippedInactive);

    public int EncodeFailures => Volatile.Read(ref _encodeFailures);

    public int PatternFrameIndex => _pattern.FrameIndex;

    public void RequestKeyframe()
    {
        Volatile.Write(ref _forceKeyFrame, 1);
        _logger.LogInformation("Outgoing video keyframe requested; next encoded frame will be IDR.");
    }

    public EncodedVideoFrame? ProduceFrame()
    {
        try
        {
            var nv12 = _pattern.NextNv12();
            var forceKey = Interlocked.Exchange(ref _forceKeyFrame, 0) == 1
                || _pattern.FrameIndex % OutgoingVideoSocketSettings.GopFrames == 1;
            return _encoder.EncodeNv12(nv12, forceKey);
        }
        catch (Exception ex)
        {
            Interlocked.Increment(ref _encodeFailures);
            Interlocked.Exchange(ref _forceKeyFrame, 1);
            _logger.LogWarning(ex, "H.264 encode failed; audio continues.");
            return null;
        }
    }

    public int ProduceAndSend(IOutgoingVideoSink sink, long startingTimestamp, int count)
    {
        if (!sink.IsSendActive)
        {
            Interlocked.Add(ref _skippedInactive, count);
            return 0;
        }

        var sent = 0;
        var timestamp = startingTimestamp;
        for (var i = 0; i < count; i++)
        {
            if (!sink.IsSendActive)
            {
                break;
            }

            var frame = ProduceFrame();
            if (frame is null || frame.AnnexB.Length == 0)
            {
                continue;
            }

            if (!sink.TrySend(frame, timestamp))
            {
                break;
            }

            timestamp += OutgoingVideoSocketSettings.TimestampStep100Ns;
            sent++;
            var total = Interlocked.Increment(ref _sent);
            if (total == 1 || total % 90 == 0)
            {
                _logger.LogInformation(
                    "Outgoing test video sent. count={Count} keyframe={Keyframe} bytes={Bytes} width={Width} height={Height}",
                    total,
                    frame.IsKeyFrame,
                    frame.AnnexB.Length,
                    frame.Width,
                    frame.Height);
            }
        }

        return sent;
    }
}
