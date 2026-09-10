namespace WaiCoach.TeamsLiveMediaWorker.Services;

/// <summary>
/// Deterministic 640x360 NV12 color bars with a moving white marker.
/// </summary>
public sealed class ColorBarTestPattern
{
    public const int Width = OutgoingVideoSocketSettings.Width;
    public const int Height = OutgoingVideoSocketSettings.Height;
    public const int FramesPerSecond = OutgoingVideoSocketSettings.FramesPerSecond;

    private static readonly (byte Y, byte U, byte V)[] Bars =
    [
        (235, 128, 128), // white
        (210, 16, 146),  // yellow
        (170, 166, 16),  // cyan
        (145, 54, 34),   // green
        (107, 202, 222), // magenta
        (82, 90, 240),   // red
        (41, 240, 110),  // blue
        (16, 128, 128)   // black
    ];

    private int _frameIndex;

    public int FrameIndex => _frameIndex;

    public int Nv12Length => Width * Height * 3 / 2;

    public byte[] NextNv12()
    {
        var frame = new byte[Nv12Length];
        RenderNv12(frame, _frameIndex);
        _frameIndex++;
        return frame;
    }

    public static void RenderNv12(Span<byte> destination, int frameIndex)
    {
        var ySize = Width * Height;
        if (destination.Length < ySize * 3 / 2)
        {
            throw new ArgumentException("NV12 buffer is too small.", nameof(destination));
        }

        var markerX = (frameIndex * 8) % Width;
        var yPlane = destination[..ySize];
        var uvPlane = destination[ySize..];

        for (var y = 0; y < Height; y++)
        {
            for (var x = 0; x < Width; x++)
            {
                var bar = Bars[x * Bars.Length / Width];
                if (x >= markerX && x < markerX + 8)
                {
                    bar = (16, 128, 128);
                }

                yPlane[y * Width + x] = bar.Y;
                if ((y & 1) == 0 && (x & 1) == 0)
                {
                    var uvIndex = (y / 2) * Width + x;
                    uvPlane[uvIndex] = bar.U;
                    uvPlane[uvIndex + 1] = bar.V;
                }
            }
        }
    }
}
