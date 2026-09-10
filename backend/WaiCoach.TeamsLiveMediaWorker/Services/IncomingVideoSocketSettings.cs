using Microsoft.Skype.Bots.Media;

namespace WaiCoach.TeamsLiveMediaWorker.Services;

/// <summary>
/// Receive-only main-video socket for Phase 2C. Outgoing H.264 uses a separate send-only socket.
/// </summary>
internal static class IncomingVideoSocketSettings
{
    public static VideoSocketSettings CreateReceiveOnly() => new()
    {
        StreamDirections = StreamDirection.Recvonly,
        ReceiveColorFormat = VideoColorFormat.NV12,
        MediaType = MediaType.Video
    };
}
