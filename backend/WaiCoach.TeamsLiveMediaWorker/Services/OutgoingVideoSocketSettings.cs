using Microsoft.Skype.Bots.Media;

namespace WaiCoach.TeamsLiveMediaWorker.Services;

/// <summary>
/// Send-only main-video socket for Phase 2D H.264 test pattern.
/// Teams requires at least one H264_320x180 format in SupportedSendVideoFormats.
/// </summary>
internal static class OutgoingVideoSocketSettings
{
    public static IReadOnlyList<VideoFormat> RequiredSendFormats { get; } =
    [
        VideoFormat.H264_320x180_15Fps,
        VideoFormat.H264_320x180_7_5Fps,
        VideoFormat.H264_320x180_3_75Fps,
        VideoFormat.H264_320x180_1_875Fps,
        VideoFormat.H264_640x360_30Fps
    ];

    public static VideoFormat PrimarySendFormat => VideoFormat.H264_640x360_30Fps;

    public const int Width = 640;
    public const int Height = 360;
    public const int FramesPerSecond = 30;
    public const int BitrateBitsPerSecond = 400_000;
    public const int GopFrames = 30;
    public const long TimestampStep100Ns = 10_000_000 / FramesPerSecond;

    public static VideoSocketSettings CreateH264Send() => new()
    {
        StreamDirections = StreamDirection.Sendonly,
        MediaType = MediaType.Video,
        MaxConcurrentSendStreams = 1,
        SupportedSendVideoFormats = RequiredSendFormats.ToList()
    };

    /// <summary>
    /// One socket that sends the coach portrait and receives the learner camera.
    /// Two sockets (Recvonly + Sendonly) are treated as multiview and break Join live.
    /// </summary>
    public static VideoSocketSettings CreateH264SendReceive() => new()
    {
        StreamDirections = StreamDirection.Sendrecv,
        MediaType = MediaType.Video,
        ReceiveColorFormat = VideoColorFormat.NV12,
        MaxConcurrentSendStreams = 1,
        SupportedSendVideoFormats = RequiredSendFormats.ToList()
    };
}
