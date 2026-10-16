using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Text;
using System.Runtime.Versioning;

namespace WaiCoach.TeamsLiveMediaWorker.Services;

/// <summary>
/// 640x360 NV12 coach portrait drawn in-process, with an AI COACH label so the meeting can see it is not a person.
/// A photo in CoachPhotos is used only when the pattern is constructed with usePhotos: true.
/// The lips stay closed until the coach is speaking, then they open with the loudness of the sent audio.
/// </summary>
public sealed class CoachPortraitPattern
{
    public const int Width = OutgoingVideoSocketSettings.Width;
    public const int Height = OutgoingVideoSocketSettings.Height;

    private const double SilenceRms = 0.006;
    private const double FullOpenRms = 0.035;

    private readonly string? _photoDirectory;
    private readonly bool _usePhotos;
    private int _frameIndex;
    private double _openness;
    private PortraitPalette _palette = PortraitPalette.ForGender(null);
    private CoachPhotoPortrait? _photo;

    public CoachPortraitPattern(string? photoDirectory = null, bool usePhotos = false)
    {
        _photoDirectory = photoDirectory;
        _usePhotos = usePhotos;
        _photo = LoadPhoto(_palette.Name);
    }

    public int FrameIndex => _frameIndex;

    public string Style => _palette.Name;

    public string? PhotoPath => _photo?.SourcePath;

    public void SetStyle(string? personaGender)
    {
        _palette = PortraitPalette.ForGender(personaGender);
        _photo = LoadPhoto(_palette.Name);
    }

    private CoachPhotoPortrait? LoadPhoto(string style)
    {
        if (!_usePhotos || !OperatingSystem.IsWindows())
        {
            return null;
        }

        try
        {
            return CoachPhotoPortrait.ForStyle(style, _photoDirectory);
        }
        catch (Exception)
        {
            return null;
        }
    }

    public static string StyleName(string? personaGender)
        => PortraitPalette.ForGender(personaGender).Name;

    public double MouthOpenness => _openness;

    /// <summary>0 open, 1 shut. A short blink about every 4.5 seconds, with a second blink every sixth time.</summary>
    internal static double BlinkAmount(int frameIndex)
    {
        const int cycle = 135;
        var t = frameIndex % cycle;
        var cover = Lid(t);
        if ((frameIndex / cycle) % 6 == 0)
        {
            cover = Math.Max(cover, Lid(t - 6));
        }

        return cover;
    }

    private static double Lid(int t) => t switch
    {
        0 => 0.55,
        1 or 2 => 1,
        3 => 0.35,
        _ => 0,
    };

    public byte[] NextNv12(bool speaking)
        => NextFrame(speaking && (_frameIndex / 4) % 2 == 0 ? 1 : 0);

    /// <param name="rms">RMS (0..1) of the audio being sent right now.</param>
    public byte[] NextNv12FromLevel(double rms)
    {
        var voiced = Math.Clamp((rms - SilenceRms) / (FullOpenRms - SilenceRms), 0, 1);
        var target = voiced <= 0 ? 0 : Math.Pow(voiced, 0.45);
        _openness += (target - _openness) * (target > _openness ? 0.9 : 0.55);
        if (_openness < 0.02)
        {
            _openness = 0;
        }

        return NextFrame(_openness);
    }

    private byte[] NextFrame(double openness)
    {
        var frame = new byte[Width * Height * 3 / 2];
        if (_photo is { } photo && OperatingSystem.IsWindows())
        {
            photo.Render(frame, openness, BlinkAmount(_frameIndex));
        }
        else
        {
            Render(frame, _palette, openness, blink: _frameIndex % 110 < 4);
            StampAiBadge(frame);
        }

        _frameIndex++;
        return frame;
    }

    public static void Render(Span<byte> destination, string? personaGender, bool mouthOpen, bool blink)
        => Render(destination, PortraitPalette.ForGender(personaGender), mouthOpen ? 1 : 0, blink);

    private static void Render(Span<byte> destination, PortraitPalette palette, double mouthOpen, bool blink)
    {
        var ySize = Width * Height;
        if (destination.Length < ySize * 3 / 2)
        {
            throw new ArgumentException("NV12 buffer is too small.", nameof(destination));
        }

        var yPlane = destination[..ySize];
        var uvPlane = destination[ySize..];
        FillVertical(yPlane, uvPlane, palette.BackgroundTop, palette.BackgroundBottom);
        FillEllipse(yPlane, uvPlane, 320, 250, palette.HairBackRx, palette.HairBackRy, palette.Hair);
        FillEllipse(yPlane, uvPlane, 210, 330, 130, 90, palette.Clothing);
        FillEllipse(yPlane, uvPlane, 430, 330, 130, 90, palette.Clothing);
        FillEllipse(yPlane, uvPlane, 320, 300, 150, 100, palette.Clothing);
        FillEllipse(yPlane, uvPlane, 320, 268, 36, 28, palette.Shirt);
        FillEllipse(yPlane, uvPlane, 320, 248, 28, 42, palette.SkinShadow);
        FillEllipse(yPlane, uvPlane, 248, 188, 16, 22, palette.Skin);
        FillEllipse(yPlane, uvPlane, 392, 188, 16, 22, palette.Skin);
        FillEllipse(yPlane, uvPlane, 328, 188, palette.FaceRx + 6, palette.FaceRy + 4, palette.SkinShadow);
        FillEllipse(yPlane, uvPlane, 320, 180, palette.FaceRx, palette.FaceRy, palette.Skin);
        FillEllipse(yPlane, uvPlane, 300, 140, 50, 28, palette.SkinHighlight);
        FillEllipse(yPlane, uvPlane, 320, 78, palette.HairCapRx, palette.HairCapRy, palette.Hair);
        if (palette.SideHair)
        {
            FillEllipse(yPlane, uvPlane, 214, 210, 28, 70, palette.Hair);
            FillEllipse(yPlane, uvPlane, 426, 210, 28, 70, palette.Hair);
        }

        FillEllipse(yPlane, uvPlane, 274, 148, 22, 4, palette.Brow);
        FillEllipse(yPlane, uvPlane, 366, 148, 22, 4, palette.Brow);
        FillEllipse(yPlane, uvPlane, 278, 172, blink ? 18 : 16, blink ? 2 : 11, palette.EyeWhite);
        FillEllipse(yPlane, uvPlane, 362, 172, blink ? 18 : 16, blink ? 2 : 11, palette.EyeWhite);
        if (!blink)
        {
            FillEllipse(yPlane, uvPlane, 278, 174, 7, 7, palette.Iris);
            FillEllipse(yPlane, uvPlane, 362, 174, 7, 7, palette.Iris);
            FillEllipse(yPlane, uvPlane, 278, 174, 3, 3, palette.Pupil);
            FillEllipse(yPlane, uvPlane, 362, 174, 3, 3, palette.Pupil);
        }

        FillEllipse(yPlane, uvPlane, 320, 196, 8, 16, palette.SkinShadow);
        FillEllipse(yPlane, uvPlane, 308, 214, 4, 3, palette.SkinShadow);
        FillEllipse(yPlane, uvPlane, 332, 214, 4, 3, palette.SkinShadow);
        if (palette.Blush)
        {
            FillEllipse(yPlane, uvPlane, 250, 206, 16, 8, palette.BlushColor);
            FillEllipse(yPlane, uvPlane, 390, 206, 16, 8, palette.BlushColor);
        }

        if (mouthOpen >= 0.08)
        {
            FillEllipse(yPlane, uvPlane, 320, 236, 26 + (int)(2 * mouthOpen), 8 + (int)Math.Round(10 * mouthOpen), palette.Lip);
            FillEllipse(yPlane, uvPlane, 320, 238, 14 + (int)(2 * mouthOpen), 2 + (int)Math.Round(8 * mouthOpen), palette.Mouth);
        }
        else
        {
            FillEllipse(yPlane, uvPlane, 320, 230, 24, 5, palette.Lip);
            FillEllipse(yPlane, uvPlane, 320, 236, 22, 6, palette.Lip);
        }
    }

    private static readonly Lazy<AiBadge?> Badge = new(CreateAiBadge);

    private static void StampAiBadge(Span<byte> frame)
    {
        if (Badge.Value is not { } badge)
        {
            return;
        }

        var ySize = Width * Height;
        for (var y = 0; y < badge.Height; y++)
        {
            var dest = (badge.Y + y) * Width + badge.X;
            var src = y * badge.Width;
            badge.Pixels.AsSpan(src, badge.Width).CopyTo(frame.Slice(dest, badge.Width));
        }

        for (var y = 0; y < badge.Height; y += 2)
        {
            var dest = ySize + ((badge.Y + y) / 2) * Width + badge.X;
            var src = badge.Width * badge.Height + (y / 2) * badge.Width;
            badge.Pixels.AsSpan(src, badge.Width).CopyTo(frame.Slice(dest, badge.Width));
        }
    }

    private static AiBadge? CreateAiBadge()
    {
        if (!OperatingSystem.IsWindows())
        {
            return null;
        }

        try
        {
            return CreateAiBadgeWindows();
        }
        catch (Exception)
        {
            return null;
        }
    }

    [SupportedOSPlatform("windows")]
    private static AiBadge CreateAiBadgeWindows()
    {
        const int w = 168;
        const int h = 40;
        using var bmp = new Bitmap(w, h, System.Drawing.Imaging.PixelFormat.Format24bppRgb);
        using (var g = Graphics.FromImage(bmp))
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
            g.Clear(Color.FromArgb(21, 78, 196));
            using var font = new Font("Segoe UI", 16, FontStyle.Bold, GraphicsUnit.Pixel);
            using var brush = new SolidBrush(Color.White);
            var size = g.MeasureString("AI COACH", font);
            g.DrawString("AI COACH", font, brush, (w - size.Width) / 2, (h - size.Height) / 2);
        }

        var data = bmp.LockBits(new Rectangle(0, 0, w, h), System.Drawing.Imaging.ImageLockMode.ReadOnly, bmp.PixelFormat);
        try
        {
            var stride = data.Stride;
            var bgr = new byte[stride * h];
            System.Runtime.InteropServices.Marshal.Copy(data.Scan0, bgr, 0, bgr.Length);
            var nv12 = new byte[w * h * 3 / 2];
            for (var y = 0; y < h; y++)
            {
                for (var x = 0; x < w; x++)
                {
                    var p = y * stride + x * 3;
                    int b = bgr[p], gr = bgr[p + 1], r = bgr[p + 2];
                    nv12[y * w + x] = (byte)Math.Clamp(16 + ((66 * r + 129 * gr + 25 * b + 128) >> 8), 0, 255);
                }
            }

            var ySize = w * h;
            for (var y = 0; y < h; y += 2)
            {
                for (var x = 0; x < w; x += 2)
                {
                    int r = 0, gr = 0, b = 0;
                    for (var dy = 0; dy < 2; dy++)
                    {
                        for (var dx = 0; dx < 2; dx++)
                        {
                            var p = (y + dy) * stride + (x + dx) * 3;
                            b += bgr[p];
                            gr += bgr[p + 1];
                            r += bgr[p + 2];
                        }
                    }

                    r /= 4;
                    gr /= 4;
                    b /= 4;
                    var uv = ySize + (y / 2) * w + x;
                    nv12[uv] = (byte)Math.Clamp(128 + ((-38 * r - 74 * gr + 112 * b + 128) >> 8), 0, 255);
                    nv12[uv + 1] = (byte)Math.Clamp(128 + ((112 * r - 94 * gr - 18 * b + 128) >> 8), 0, 255);
                }
            }

            return new AiBadge(24, 16, w, h, nv12);
        }
        finally
        {
            bmp.UnlockBits(data);
        }
    }

    private readonly record struct AiBadge(int X, int Y, int Width, int Height, byte[] Pixels);

    private static void FillVertical(Span<byte> yPlane, Span<byte> uvPlane, Yuv top, Yuv bottom)
    {
        for (var y = 0; y < Height; y++)
        {
            var blend = y / (double)(Height - 1);
            var color = Lerp(top, bottom, blend);
            var row = y * Width;
            for (var x = 0; x < Width; x++)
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

    private static Yuv Lerp(Yuv a, Yuv b, double t)
        => new(
            (byte)(a.Y + (b.Y - a.Y) * t),
            (byte)(a.U + (b.U - a.U) * t),
            (byte)(a.V + (b.V - a.V) * t));

    private readonly record struct Yuv(byte Y, byte U, byte V);

    private readonly record struct PortraitPalette(
        string Name,
        Yuv BackgroundTop,
        Yuv BackgroundBottom,
        Yuv Clothing,
        Yuv Shirt,
        Yuv Hair,
        Yuv Skin,
        Yuv SkinShadow,
        Yuv SkinHighlight,
        Yuv EyeWhite,
        Yuv Iris,
        Yuv Pupil,
        Yuv Brow,
        Yuv Lip,
        Yuv Mouth,
        Yuv BlushColor,
        bool SideHair,
        bool Blush,
        int FaceRx,
        int FaceRy,
        int HairBackRx,
        int HairBackRy,
        int HairCapRx,
        int HairCapRy)
    {
        public static PortraitPalette ForGender(string? personaGender)
        {
            var value = personaGender?.Trim().ToLowerInvariant() ?? string.Empty;
            if (value is "female" or "woman" or "feminine" or "f")
            {
                return new PortraitPalette(
                    "feminine",
                    new Yuv(168, 132, 168),
                    new Yuv(92, 148, 186),
                    new Yuv(78, 150, 188),
                    new Yuv(220, 128, 140),
                    new Yuv(36, 128, 142),
                    new Yuv(196, 108, 152),
                    new Yuv(160, 112, 154),
                    new Yuv(214, 106, 150),
                    new Yuv(235, 128, 128),
                    new Yuv(70, 140, 110),
                    new Yuv(20, 128, 128),
                    new Yuv(32, 128, 140),
                    new Yuv(120, 140, 180),
                    new Yuv(40, 140, 160),
                    new Yuv(170, 130, 170),
                    true,
                    true,
                    86,
                    108,
                    150,
                    170,
                    100,
                    52);
            }

            if (value is "male" or "man" or "masculine" or "m")
            {
                return new PortraitPalette(
                    "masculine",
                    new Yuv(88, 136, 118),
                    new Yuv(42, 128, 118),
                    new Yuv(46, 118, 124),
                    new Yuv(210, 120, 136),
                    new Yuv(24, 128, 128),
                    new Yuv(168, 114, 146),
                    new Yuv(132, 118, 148),
                    new Yuv(186, 112, 146),
                    new Yuv(230, 128, 128),
                    new Yuv(58, 132, 118),
                    new Yuv(16, 128, 128),
                    new Yuv(22, 128, 128),
                    new Yuv(96, 140, 168),
                    new Yuv(36, 140, 156),
                    new Yuv(150, 124, 156),
                    false,
                    false,
                    96,
                    104,
                    110,
                    90,
                    104,
                    40);
            }

            return new PortraitPalette(
                "neutral",
                new Yuv(128, 120, 150),
                new Yuv(64, 128, 150),
                new Yuv(70, 132, 150),
                new Yuv(214, 124, 138),
                new Yuv(32, 128, 134),
                new Yuv(180, 112, 148),
                new Yuv(146, 116, 150),
                new Yuv(198, 110, 148),
                new Yuv(232, 128, 128),
                new Yuv(64, 136, 114),
                new Yuv(18, 128, 128),
                new Yuv(28, 128, 132),
                new Yuv(108, 140, 174),
                new Yuv(38, 140, 158),
                new Yuv(160, 126, 162),
                false,
                false,
                90,
                106,
                128,
                130,
                102,
                46);
        }
    }
}
