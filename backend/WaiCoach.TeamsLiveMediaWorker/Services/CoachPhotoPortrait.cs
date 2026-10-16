using System.Collections.Concurrent;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Text.Json;

namespace WaiCoach.TeamsLiveMediaWorker.Services;

/// <summary>
/// Coach photo from CoachPhotos/{style}.jpg. An optional {style}-open.jpg is blended over the lips while speaking,
/// and {style}.json gives the crop plus mouth and eye ovals in source pixels. Eyes blink on their own.
/// </summary>
[SupportedOSPlatform("windows")]
public sealed class CoachPhotoPortrait
{
    public const int Width = OutgoingVideoSocketSettings.Width;
    public const int Height = OutgoingVideoSocketSettings.Height;

    private static readonly string[] Extensions = [".jpg", ".jpeg", ".png"];
    private static readonly ConcurrentDictionary<string, CoachPhotoPortrait?> Cache = new(StringComparer.OrdinalIgnoreCase);

    private readonly byte[] _base;
    private readonly byte[]? _speaking;
    private readonly MouthBlend? _mouth;
    private readonly Eye[] _eyes;

    private CoachPhotoPortrait(string sourcePath, byte[] baseNv12, byte[]? speakingNv12, MouthBlend? mouth, Eye[] eyes)
    {
        SourcePath = sourcePath;
        _base = baseNv12;
        _speaking = speakingNv12;
        _mouth = mouth;
        _eyes = eyes;
    }

    public string SourcePath { get; }

    public bool HasMouth => _speaking is not null && _mouth is not null;

    public static string DefaultDirectory => Path.Combine(AppContext.BaseDirectory, "CoachPhotos");

    /// <summary>Photo for the style; neutral falls back to feminine (the default voice is female).</summary>
    public static CoachPhotoPortrait? ForStyle(string style, string? directory = null)
    {
        if (!OperatingSystem.IsWindows())
        {
            return null;
        }

        var dir = directory ?? DefaultDirectory;
        return Load(dir, style) ?? (style == "neutral" ? Load(dir, "feminine") : null);
    }

    private static CoachPhotoPortrait? Load(string directory, string style)
        => Cache.GetOrAdd(Path.Combine(directory, style), key =>
        {
            var path = Extensions.Select(ext => key + ext).FirstOrDefault(File.Exists);
            if (path is null)
            {
                return null;
            }

            var openPath = Extensions.Select(ext => key + "-open" + ext).FirstOrDefault(File.Exists);
            return FromFile(path, key + ".json", openPath);
        });

    public static CoachPhotoPortrait FromFile(string imagePath, string? sidecarPath, string? openImagePath = null)
    {
        using var source = new Bitmap(imagePath);
        var settings = ReadSettings(sidecarPath);
        var crop = settings?.Crop is { Width: > 0, Height: > 0 } c
            ? Rectangle.Intersect(new Rectangle(c.X, c.Y, c.Width, c.Height), new Rectangle(0, 0, source.Width, source.Height))
            : new Rectangle(0, 0, source.Width, source.Height);

        var scale = Math.Min(Width / (double)crop.Width, Height / (double)crop.Height);
        var fitWidth = (int)Math.Round(crop.Width * scale);
        var fitHeight = (int)Math.Round(crop.Height * scale);
        var fit = new Rectangle((Width - fitWidth) / 2, (Height - fitHeight) / 2, fitWidth, fitHeight);

        using var frame = new Bitmap(Width, Height, PixelFormat.Format24bppRgb);
        using (var g = Graphics.FromImage(frame))
        {
            DrawBlurredBackground(g, source, crop);
            g.InterpolationMode = InterpolationMode.HighQualityBicubic;
            g.PixelOffsetMode = PixelOffsetMode.HighQuality;
            g.DrawImage(source, fit, crop, GraphicsUnit.Pixel);
        }

        var closed = ToNv12(frame);
        byte[]? speaking = null;
        MouthBlend? mouth = null;
        if (openImagePath is not null && File.Exists(openImagePath) && settings?.OpenMouth is { Width: > 0 } openMouth && settings.Mouth is { Width: > 0 } closedMouth)
        {
            using var openSource = new Bitmap(openImagePath);
            using var openFrame = new Bitmap(Width, Height, PixelFormat.Format24bppRgb);
            using (var g = Graphics.FromImage(openFrame))
            {
                DrawBlurredBackground(g, openSource, crop);
                g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                g.PixelOffsetMode = PixelOffsetMode.HighQuality;
                g.DrawImage(openSource, fit, crop, GraphicsUnit.Pixel);
            }

            var closedAt = Place(crop, fit, scale, closedMouth);
            var openAt = Place(crop, fit, scale, openMouth);
            speaking = ToNv12(openFrame);
            mouth = new MouthBlend(closedAt.X, closedAt.Y, openAt.Rx, openAt.Ry, openAt.X - closedAt.X, openAt.Y - closedAt.Y);
        }

        var eyes = (settings?.Eyes ?? [])
            .Where(eye => eye.Width > 0 && eye.Height > 0)
            .Select(eye =>
            {
                var placed = Place(crop, fit, scale, eye);
                return new Eye(placed.X, placed.Y, placed.Rx, placed.Ry);
            })
            .ToArray();

        return new CoachPhotoPortrait(imagePath, closed, speaking, mouth, eyes);
    }

    /// <param name="openness">0 = resting smile, 1 = the speaking photo's mouth.</param>
    /// <param name="blink">0 = eyes open, 1 = eyes closed.</param>
    public void Render(Span<byte> destination, double openness, double blink = 0)
    {
        _base.CopyTo(destination);
        if (_speaking is not null && _mouth is { } mouth && openness >= 0.03)
        {
            // Cap the photo blend. A full swap of the speaking photo dirties the face.
            BlendMouth(destination, _speaking, mouth, Math.Clamp(openness, 0, 1) * 0.4);
        }

        if (blink >= 0.04)
        {
            foreach (var eye in _eyes)
            {
                CloseEye(destination, eye, Math.Clamp(blink, 0, 1));
            }
        }
    }

    private static void BlendMouth(Span<byte> frame, byte[] speaking, MouthBlend mouth, double openness)
    {
        var ySize = Width * Height;
        var left = Math.Max(0, (int)Math.Floor(mouth.X - mouth.Rx));
        var right = Math.Min(Width - 1, (int)Math.Ceiling(mouth.X + mouth.Rx));
        var top = Math.Max(0, (int)Math.Floor(mouth.Y - mouth.Ry));
        var bottom = Math.Min(Height - 1, (int)Math.Ceiling(mouth.Y + mouth.Ry));
        for (var y = top; y <= bottom; y++)
        {
            for (var x = left; x <= right; x++)
            {
                var weight = openness * MouthFeather(x, y, mouth.X, mouth.Y, mouth.Rx, mouth.Ry);
                if (weight < 0.02)
                {
                    continue;
                }

                var sx = Math.Clamp((int)Math.Round(x + mouth.OffsetX), 0, Width - 1);
                var sy = Math.Clamp((int)Math.Round(y + mouth.OffsetY), 0, Height - 1);
                var at = y * Width + x;
                frame[at] = Lerp(frame[at], speaking[sy * Width + sx], weight);
                if ((y & 1) == 0 && (x & 1) == 0)
                {
                    var uv = ySize + (y / 2) * Width + x;
                    var from = ySize + (sy / 2) * Width + (sx & ~1);
                    frame[uv] = Lerp(frame[uv], speaking[from], weight);
                    frame[uv + 1] = Lerp(frame[uv + 1], speaking[from + 1], weight);
                }
            }
        }
    }

    private static void CloseEye(Span<byte> frame, Eye eye, double blink)
    {
        var ySize = Width * Height;
        var left = Math.Max(0, (int)Math.Floor(eye.X - eye.Rx));
        var right = Math.Min(Width - 1, (int)Math.Ceiling(eye.X + eye.Rx));
        var top = Math.Max(0, (int)Math.Floor(eye.Y - eye.Ry));
        var bottom = Math.Min(Height - 1, (int)Math.Ceiling(eye.Y + eye.Ry));
        var skinY = Math.Min(Height - 1, bottom + 3);
        var span = Math.Max(1, bottom - top);
        for (var y = top; y <= bottom; y++)
        {
            var down = (y - top) / (double)span;
            if (down > blink)
            {
                continue;
            }

            var lash = blink - down < 0.16;
            for (var x = left; x <= right; x++)
            {
                var weight = Feather(x, y, eye.X, eye.Y, eye.Rx, eye.Ry);
                if (weight <= 0)
                {
                    continue;
                }

                var at = y * Width + x;
                var skin = frame[skinY * Width + x];
                if (lash)
                {
                    skin = (byte)Math.Max(16, skin - 55);
                }

                frame[at] = Lerp(frame[at], skin, weight);
                if ((y & 1) == 0 && (x & 1) == 0)
                {
                    var uv = ySize + (y / 2) * Width + x;
                    var from = ySize + (skinY / 2) * Width + (x & ~1);
                    frame[uv] = Lerp(frame[uv], frame[from], weight);
                    frame[uv + 1] = Lerp(frame[uv + 1], frame[from + 1], weight);
                }
            }
        }
    }

    /// <summary>Soft lip edge so the speaking photo does not leave a hard oval on the face.</summary>
    private static double MouthFeather(double x, double y, double cx, double cy, double rx, double ry)
    {
        var d = ((x - cx) * (x - cx)) / (rx * rx) + ((y - cy) * (y - cy)) / (ry * ry);
        if (d >= 1)
        {
            return 0;
        }

        return d <= 0.25 ? 1 : (1 - d) / 0.75;
    }

    private static double Feather(double x, double y, double cx, double cy, double rx, double ry)
    {
        var d = ((x - cx) * (x - cx)) / (rx * rx) + ((y - cy) * (y - cy)) / (ry * ry);
        if (d >= 1)
        {
            return 0;
        }

        return d <= 0.72 ? 1 : (1 - d) / 0.28;
    }

    private static byte Lerp(byte from, byte to, double weight)
        => (byte)Math.Round(from + (to - from) * weight);

    private static Placed Place(Rectangle crop, Rectangle fit, double scale, OvalSettings oval)
        => new(
            fit.X + (oval.X - crop.X) * scale,
            fit.Y + (oval.Y - crop.Y) * scale,
            Math.Max(2, oval.Width * scale / 2),
            Math.Max(2, oval.Height * scale / 2));

    private static void DrawBlurredBackground(Graphics g, Image source, Rectangle crop)
    {
        var coverHeight = Math.Min(crop.Height, crop.Width * Height / Width);
        var coverWidth = Math.Min(crop.Width, coverHeight * Width / Height);
        var cover = new Rectangle(
            crop.X + (crop.Width - coverWidth) / 2,
            crop.Y + (crop.Height - coverHeight) / 3,
            coverWidth,
            coverHeight);

        using var small = new Bitmap(24, 14, PixelFormat.Format24bppRgb);
        using (var sg = Graphics.FromImage(small))
        {
            sg.InterpolationMode = InterpolationMode.HighQualityBilinear;
            sg.DrawImage(source, new Rectangle(0, 0, small.Width, small.Height), cover, GraphicsUnit.Pixel);
        }

        g.InterpolationMode = InterpolationMode.HighQualityBilinear;
        g.PixelOffsetMode = PixelOffsetMode.Half;
        g.DrawImage(small, new Rectangle(0, 0, Width, Height));
        using var veil = new SolidBrush(Color.FromArgb(70, 245, 248, 252));
        g.FillRectangle(veil, 0, 0, Width, Height);
    }

    private static byte[] ToNv12(Bitmap frame)
    {
        var data = frame.LockBits(new Rectangle(0, 0, Width, Height), ImageLockMode.ReadOnly, PixelFormat.Format24bppRgb);
        try
        {
            var bgr = new byte[data.Stride * Height];
            Marshal.Copy(data.Scan0, bgr, 0, bgr.Length);
            var nv12 = new byte[Width * Height * 3 / 2];
            var ySize = Width * Height;
            for (var y = 0; y < Height; y++)
            {
                for (var x = 0; x < Width; x++)
                {
                    var p = y * data.Stride + x * 3;
                    int b = bgr[p], gr = bgr[p + 1], r = bgr[p + 2];
                    nv12[y * Width + x] = (byte)Math.Clamp(16 + ((66 * r + 129 * gr + 25 * b + 128) >> 8), 0, 255);
                }
            }

            for (var y = 0; y < Height; y += 2)
            {
                for (var x = 0; x < Width; x += 2)
                {
                    int r = 0, gr = 0, b = 0;
                    for (var dy = 0; dy < 2; dy++)
                    {
                        for (var dx = 0; dx < 2; dx++)
                        {
                            var p = (y + dy) * data.Stride + (x + dx) * 3;
                            b += bgr[p];
                            gr += bgr[p + 1];
                            r += bgr[p + 2];
                        }
                    }

                    r /= 4;
                    gr /= 4;
                    b /= 4;
                    var uv = ySize + (y / 2) * Width + x;
                    nv12[uv] = (byte)Math.Clamp(128 + ((-38 * r - 74 * gr + 112 * b + 128) >> 8), 0, 255);
                    nv12[uv + 1] = (byte)Math.Clamp(128 + ((112 * r - 94 * gr - 18 * b + 128) >> 8), 0, 255);
                }
            }

            return nv12;
        }
        finally
        {
            frame.UnlockBits(data);
        }
    }

    private static PhotoSettings? ReadSettings(string? sidecarPath)
    {
        if (sidecarPath is null || !File.Exists(sidecarPath))
        {
            return null;
        }

        return JsonSerializer.Deserialize<PhotoSettings>(
            File.ReadAllText(sidecarPath),
            new JsonSerializerOptions { PropertyNameCaseInsensitive = true });
    }

    private readonly record struct Placed(double X, double Y, double Rx, double Ry);

    private readonly record struct MouthBlend(double X, double Y, double Rx, double Ry, double OffsetX, double OffsetY);

    private readonly record struct Eye(double X, double Y, double Rx, double Ry);

    private sealed record PhotoSettings(CropSettings? Crop, OvalSettings? Mouth, OvalSettings? OpenMouth, OvalSettings[]? Eyes);

    private sealed record CropSettings(int X, int Y, int Width, int Height);

    private sealed record OvalSettings(double X, double Y, double Width, double Height);
}
