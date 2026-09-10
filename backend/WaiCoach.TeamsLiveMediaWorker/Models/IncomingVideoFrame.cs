namespace WaiCoach.TeamsLiveMediaWorker.Models;

/// <summary>
/// Incoming Teams video metadata only. Pixel buffers are disposed on the media callback
/// and are never queued, logged, or written to disk.
/// </summary>
public sealed record IncomingVideoFrame(
    int Width,
    int Height,
    string ColorFormat,
    double? FrameRate,
    long Timestamp,
    uint MediaSourceId,
    int SocketId,
    string? ParticipantId);
