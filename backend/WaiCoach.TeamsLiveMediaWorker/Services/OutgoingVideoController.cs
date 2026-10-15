namespace WaiCoach.TeamsLiveMediaWorker.Services;

public interface IOutgoingVideoSink
{
    bool IsSendActive { get; }

    bool TrySend(EncodedVideoFrame frame, long timestamp);
}

/// <summary>
/// Draws the coach portrait, encodes H.264, and only sends while the sink is Active.
/// GOP: 30 frames (1s at 30fps). First frame and VideoKeyFrameNeeded force an IDR.
/// </summary>
public sealed class OutgoingVideoController
{
    private readonly IH264Encoder _encoder;
    private readonly CoachPortraitPattern _portrait = new();
    private readonly ILogger _logger;
    private Func<bool>? _isSpeaking;
    private Func<double>? _mouthLevel;
    private int _forceKeyFrame = 1;
    private int _sent;
    private int _skippedInactive;
    private int _encodeFailures;

    public OutgoingVideoController(IH264Encoder encoder, ILogger logger)
    {
        _encoder = encoder;
        _logger = logger;
    }

    public string PortraitStyle => _portrait.Style;

    public void SetSpeakingSource(Func<bool>? isSpeaking) => _isSpeaking = isSpeaking;

    /// <summary>RMS (0..1) of the audio currently sent to Teams; takes precedence over the speaking flag.</summary>
    public void SetMouthLevelSource(Func<double>? mouthLevel) => _mouthLevel = mouthLevel;

    public void SetPortraitStyle(string? personaGender) => _portrait.SetStyle(personaGender);

    public int SentCount => Volatile.Read(ref _sent);

    public int SkippedWhileInactive => Volatile.Read(ref _skippedInactive);

    public int EncodeFailures => Volatile.Read(ref _encodeFailures);

    public int PatternFrameIndex => _portrait.FrameIndex;

    public void RequestKeyframe()
    {
        Volatile.Write(ref _forceKeyFrame, 1);
        _logger.LogInformation("Outgoing video keyframe requested; next encoded frame will be IDR.");
    }

    public EncodedVideoFrame? ProduceFrame()
    {
        try
        {
            var nv12 = _mouthLevel is { } level
                ? _portrait.NextNv12FromLevel(level())
                : _portrait.NextNv12(_isSpeaking?.Invoke() == true);
            var forceKey = Interlocked.Exchange(ref _forceKeyFrame, 0) == 1
                || _portrait.FrameIndex % OutgoingVideoSocketSettings.GopFrames == 1;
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
                    "Outgoing coach portrait sent. count={Count} keyframe={Keyframe} bytes={Bytes} width={Width} height={Height} style={Style} photo={Photo} mouth={Mouth:0.00}",
                    total,
                    frame.IsKeyFrame,
                    frame.AnnexB.Length,
                    frame.Width,
                    frame.Height,
                    _portrait.Style,
                    _portrait.PhotoPath is { } path ? Path.GetFileName(path) : "drawn",
                    _portrait.MouthOpenness);
            }
        }

        return sent;
    }
}
