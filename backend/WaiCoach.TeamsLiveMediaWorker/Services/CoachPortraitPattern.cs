namespace WaiCoach.TeamsLiveMediaWorker.Services;

/// <summary>
/// 640x360 NV12 portrait drawn in-process. No image service and no extra charge.
/// The mouth opens and closes while the coach is speaking.
/// </summary>
public sealed class CoachPortraitPattern
{
    public const int Width = OutgoingVideoSocketSettings.Width;
    public const int Height = OutgoingVideoSocketSettings.Height;

    private int _frameIndex;
    private PortraitPalette _palette = PortraitPalette.ForGender(null);

    public int FrameIndex => _frameIndex;

    public string Style => _palette.Name;

    public void SetStyle(string? personaGender) => _palette = PortraitPalette.ForGender(personaGender);

    public static string StyleName(string? personaGender)
    {
        var pattern = new CoachPortraitPattern();
        pattern.SetStyle(personaGender);
        return pattern.Style;
    }

    public byte[] NextNv12(bool speaking)
    {
        var frame = new byte[Width * Height * 3 / 2];
        var talking = speaking && (_frameIndex / 5) % 2 == 0;
        var blink = _frameIndex % 96 < 4;
        Render(frame, _palette, talking, blink);
        _frameIndex++;
        return frame;
    }

    public static void Render(Span<byte> destination, string? personaGender, bool mouthOpen, bool blink)
        => Render(destination, PortraitPalette.ForGender(personaGender), mouthOpen, blink);

    private static void Render(Span<byte> destination, PortraitPalette palette, bool mouthOpen, bool blink)
    {
        var ySize = Width * Height;
        if (destination.Length < ySize * 3 / 2)
        {
            throw new ArgumentException("NV12 buffer is too small.", nameof(destination));
        }

        var yPlane = destination[..ySize];
        var uvPlane = destination[ySize..];
        Fill(yPlane, uvPlane, 0, 0, Width, Height, palette.Background);
        FillEllipse(yPlane, uvPlane, 320, 300, 210, 120, palette.Clothing);
        FillEllipse(yPlane, uvPlane, 320, 168, palette.HairRx, palette.HairRy, palette.Hair);
        FillEllipse(yPlane, uvPlane, 320, 176, 92, 112, palette.Skin);
        FillEllipse(yPlane, uvPlane, 278, 168, blink ? 16 : 14, blink ? 3 : 10, palette.Eye);
        FillEllipse(yPlane, uvPlane, 362, 168, blink ? 16 : 14, blink ? 3 : 10, palette.Eye);
        if (!blink)
        {
            FillEllipse(yPlane, uvPlane, 278, 168, 5, 5, palette.Pupil);
            FillEllipse(yPlane, uvPlane, 362, 168, 5, 5, palette.Pupil);
        }

        if (mouthOpen)
        {
            FillEllipse(yPlane, uvPlane, 320, 232, 24, 16, palette.Mouth);
        }
        else
        {
            FillEllipse(yPlane, uvPlane, 320, 228, 26, 4, palette.Mouth);
        }
    }

    private static void Fill(Span<byte> yPlane, Span<byte> uvPlane, int left, int top, int width, int height, Yuv color)
    {
        var right = Math.Min(Width, left + width);
        var bottom = Math.Min(Height, top + height);
        left = Math.Max(0, left);
        top = Math.Max(0, top);
        for (var y = top; y < bottom; y++)
        {
            var row = y * Width;
            for (var x = left; x < right; x++)
            {
                yPlane[row + x] = color.Y;
                if ((y & 1) == 0 && (x & 1) == 0)
                {
                    var uv = (y / 2) * Width + x;
                    uvPlane[uv] = color.U;
                    uvPlane[uv + 1] = color.V;
                }
            }
        }
    }

    private static void FillEllipse(Span<byte> yPlane, Span<byte> uvPlane, int cx, int cy, int rx, int ry, Yuv color)
    {
        if (rx <= 0 || ry <= 0)
        {
            return;
        }

        var left = Math.Max(0, cx - rx);
        var right = Math.Min(Width - 1, cx + rx);
        var top = Math.Max(0, cy - ry);
        var bottom = Math.Min(Height - 1, cy + ry);
        var rx2 = (double)rx * rx;
        var ry2 = (double)ry * ry;
        for (var y = top; y <= bottom; y++)
        {
            var dy = y - cy;
            var row = y * Width;
            for (var x = left; x <= right; x++)
            {
                var dx = x - cx;
                if ((dx * dx) / rx2 + (dy * dy) / ry2 > 1)
                {
                    continue;
                }

                yPlane[row + x] = color.Y;
                if ((y & 1) == 0 && (x & 1) == 0)
                {
                    var uv = (y / 2) * Width + x;
                    uvPlane[uv] = color.U;
                    uvPlane[uv + 1] = color.V;
                }
            }
        }
    }

    private readonly record struct Yuv(byte Y, byte U, byte V);

    private readonly record struct PortraitPalette(
        string Name,
        Yuv Background,
        Yuv Clothing,
        Yuv Hair,
        Yuv Skin,
        Yuv Eye,
        Yuv Pupil,
        Yuv Mouth,
        int HairRx,
        int HairRy)
    {
        public static PortraitPalette ForGender(string? personaGender)
        {
            var value = personaGender?.Trim().ToLowerInvariant() ?? string.Empty;
            if (value is "female" or "woman" or "feminine" or "f")
            {
                return new PortraitPalette(
                    "feminine",
                    new Yuv(180, 120, 150),
                    new Yuv(90, 140, 180),
                    new Yuv(40, 128, 140),
                    new Yuv(190, 110, 150),
                    new Yuv(235, 128, 128),
                    new Yuv(16, 128, 128),
                    new Yuv(70, 150, 180),
                    108,
                    140);
            }

            if (value is "male" or "man" or "masculine" or "m")
            {
                return new PortraitPalette(
                    "masculine",
                    new Yuv(70, 140, 110),
                    new Yuv(50, 120, 120),
                    new Yuv(28, 128, 128),
                    new Yuv(170, 112, 148),
                    new Yuv(235, 128, 128),
                    new Yuv(16, 128, 128),
                    new Yuv(60, 150, 170),
                    96,
                    108);
            }

            return new PortraitPalette(
                "neutral",
                new Yuv(120, 110, 160),
                new Yuv(80, 130, 150),
                new Yuv(36, 128, 132),
                new Yuv(180, 112, 148),
                new Yuv(235, 128, 128),
                new Yuv(16, 128, 128),
                new Yuv(64, 150, 176),
                100,
                124);
        }
    }
}
