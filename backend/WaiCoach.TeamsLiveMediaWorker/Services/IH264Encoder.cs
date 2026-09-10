namespace WaiCoach.TeamsLiveMediaWorker.Services;

public sealed record EncodedVideoFrame(byte[] AnnexB, bool IsKeyFrame, int Width, int Height);

public interface IH264Encoder : IDisposable
{
    bool IsAvailable { get; }

    int Width { get; }

    int Height { get; }

    int FramesPerSecond { get; }

    EncodedVideoFrame EncodeNv12(ReadOnlySpan<byte> nv12, bool forceKeyFrame);
}

public sealed class EncoderUnavailableException : InvalidOperationException
{
    public EncoderUnavailableException(string message) : base(message)
    {
    }

    public EncoderUnavailableException(string message, Exception inner) : base(message, inner)
    {
    }
}
