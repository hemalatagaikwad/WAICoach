using System.Runtime.InteropServices;
using H264Sharp;

namespace WaiCoach.TeamsLiveMediaWorker.Services;

/// <summary>
/// Cisco OpenH264 encoder used when Windows Media Foundation cannot activate mfh264enc.dll.
/// OpenH264 does not emit B-frames. GOP matches the Media Foundation encoder so Teams can join mid-stream.
/// </summary>
public sealed class OpenH264Encoder : IH264Encoder
{
    private readonly object _gate = new();
    private readonly H264Encoder _encoder;
    private bool _disposed;

    private OpenH264Encoder(H264Encoder encoder, int width, int height)
    {
        _encoder = encoder;
        Width = width;
        Height = height;
        FramesPerSecond = OutgoingVideoSocketSettings.FramesPerSecond;
    }

    public bool IsAvailable => !_disposed;

    public int Width { get; }

    public int Height { get; }

    public int FramesPerSecond { get; }

    public static bool TryCreate(ILogger logger, out IH264Encoder encoder)
    {
        H264Encoder? native = null;
        try
        {
            PointAtBundledLibraries();
            native = new H264Encoder();
            native.Initialize(
                OutgoingVideoSocketSettings.Width,
                OutgoingVideoSocketSettings.Height,
                OutgoingVideoSocketSettings.BitrateBitsPerSecond,
                OutgoingVideoSocketSettings.FramesPerSecond,
                ConfigType.CameraBasic);
            native.SetOption(ENCODER_OPTION.ENCODER_OPTION_IDR_INTERVAL, OutgoingVideoSocketSettings.GopFrames);
            encoder = new OpenH264Encoder(native, OutgoingVideoSocketSettings.Width, OutgoingVideoSocketSettings.Height);
            native = null;
            logger.LogInformation(
                "H.264 encoder ready. engine=OpenH264 size={Width}x{Height} fps={Fps} bitrate={Bitrate} gop={Gop}",
                OutgoingVideoSocketSettings.Width,
                OutgoingVideoSocketSettings.Height,
                OutgoingVideoSocketSettings.FramesPerSecond,
                OutgoingVideoSocketSettings.BitrateBitsPerSecond,
                OutgoingVideoSocketSettings.GopFrames);
            return true;
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "OpenH264 encoder is unavailable.");
            native?.Dispose();
            encoder = new UnavailableH264Encoder();
            return false;
        }
    }

    public EncodedVideoFrame EncodeNv12(ReadOnlySpan<byte> nv12, bool forceKeyFrame)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        var expected = Width * Height * 3 / 2;
        if (nv12.Length < expected)
        {
            throw new ArgumentException($"NV12 frame must be {expected} bytes.", nameof(nv12));
        }

        var copy = new byte[expected];
        nv12[..expected].CopyTo(copy);
        var handle = GCHandle.Alloc(copy, GCHandleType.Pinned);
        try
        {
            lock (_gate)
            {
                if (forceKeyFrame)
                {
                    _encoder.ForceIntraFrame();
                }

                var picture = new YUVNV12ImagePointer(handle.AddrOfPinnedObject(), Width, Height);
                if (!_encoder.Encode(picture, out var encoded) || encoded is null || encoded.Length == 0)
                {
                    return new EncodedVideoFrame([], forceKeyFrame, Width, Height);
                }

                var annexB = H264AnnexB.ToAnnexB(encoded.GetAllBytes());
                return new EncodedVideoFrame(
                    annexB,
                    forceKeyFrame || H264AnnexB.ContainsIdr(annexB),
                    Width,
                    Height);
            }
        }
        finally
        {
            handle.Free();
        }
    }

    public void Dispose()
    {
        lock (_gate)
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
            _encoder.Dispose();
        }
    }

    private static void PointAtBundledLibraries()
    {
        var cisco = Path.Combine(AppContext.BaseDirectory, "openh264-2.4.1-win64.dll");
        if (File.Exists(cisco))
        {
            Defines.CiscoDllName = cisco;
        }
    }
}
