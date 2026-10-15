using System.Collections.Concurrent;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Text.Json;

namespace WaiCoach.TeamsLiveMediaWorker.Services;

/// <summary>
/// Coach photo from CoachPhotos/{style}.jpg|png with an optional {style}.json sidecar:
/// crop (source pixels) and mouth (source pixels: x, y = line between the lips, width, jawDepth, maxOpen).
/// The photo is fitted inside 640x360 over a blurred copy of itself. Speaking drops the jaw below the mouth line.
/// </summary>
[SupportedOSPlatform("windows")]
public sealed class CoachPhotoPortrait
{
    public const int Width = OutgoingVideoSocketSettings.Width;
    public const int Height = OutgoingVideoSocketSettings.Height;

    private static readonly string[] Extensions = [".jpg", ".jpeg", ".png"];
    private static readonly ConcurrentDictionary<string, CoachPhotoPortrait?> Cache = new(StringComparer.OrdinalIgnoreCase);

    private readonly byte[] _base;
    private readonly MouthGeometry? _mouth;

    private CoachPhotoPortrait(string sourcePath, byte[] baseNv12, MouthGeometry? mouth)
    {
        SourcePath = sourcePath;
        _base = baseNv12;
        _mouth = mouth;
    }

    public string SourcePath { get; }

    public bool HasMouth => _mouth is not null;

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
            return path is null ? null : FromFile(path, key + ".json");
        });

    public static CoachPhotoPortrait FromFile(string imagePath, string? sidecarPath)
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

        MouthGeometry? mouth = null;
        if (settings?.Mouth is { Width: > 0 } m)
        {
            mouth = new MouthGeometry(
                fit.X + (m.X - crop.X) * scale,
                fit.Y + (m.Y - crop.Y) * scale,
                m.Width * scale / 2,
                Math.Max(4, m.JawDepth * scale),
                Math.Max(2, (m.UpperDepth > 0 ? m.UpperDepth : 12) * scale),
                Math.Max(2, m.MaxOpen * scale));
        }

        return new CoachPhotoPortrait(imagePath, ToNv12(frame), mouth);
    }

    /// <param name="openness">0 = photo as is, 1 = jaw fully dropped.</param>
    public void Render(Span<byte> destination, double openness)
    {
        _base.CopyTo(destination);
        if (_mouth is not { } mouth || openness < 0.03)
        {
            return;
        }

        OpenJaw(destination, mouth, Math.Clamp(openness, 0, 1) * mouth.MaxOpen);
    }

    private static void OpenJaw(Span<byte> frame, MouthGeometry mouth, double open)
    {
        var src = frame.ToArray();
        var ySize = Width * Height;
        var left = Math.Max(0, (int)Math.Floor(mouth.X - mouth.HalfWidth));
        var right = Math.Min(Width - 1, (int)Math.Ceiling(mouth.X + mouth.HalfWidth));
        var top = Math.Max(0, (int)Math.Floor(mouth.Y - mouth.UpperDepth));
        var bottom = Math.Min(Height - 1, (int)Math.Ceiling(mouth.Y + mouth.JawDepth));

        for (var x = left; x <= right; x++)
        {
            var t = (x - mouth.X) / mouth.HalfWidth;
            var shape = 1 - t * t;
            if (shape <= 0)
            {
                continue;
            }

            var drop = open * Math.Pow(shape, 0.75);
            for (var y = top; y <= bottom; y++)
            {
                var (sourceY, interior) = SourceRow(y, mouth, drop);
                frame[y * Width + x] = interior >= 0
                    ? InteriorLuma(interior)
                    : SampleLuma(src, x, sourceY);
            }
        }

        for (var y = top & ~1; y <= bottom; y += 2)
        {
            for (var x = left & ~1; x <= right; x += 2)
            {
                var t = (x + 0.5 - mouth.X) / mouth.HalfWidth;
                var shape = 1 - t * t;
                if (shape <= 0)
                {
                    continue;
                }

                var drop = open * Math.Pow(shape, 0.75);
                var (sourceY, interior) = SourceRow(y + 0.5, mouth, drop);
                var uv = ySize + (y / 2) * Width + x;
                if (interior >= 0)
                {
                    frame[uv] = 124;
                    frame[uv + 1] = 146;
                }
                else
                {
                    var row = Math.Clamp((int)Math.Round(sourceY) / 2, 0, Height / 2 - 1);
                    var from = ySize + row * Width + x;
                    frame[uv] = src[from];
                    frame[uv + 1] = src[from + 1];
                }
            }
        }
    }

    /// <summary>
    /// Lower lip and jaw move down by 3/4 of the opening, upper lip and teeth up by 1/4, both fading out with distance.
    /// Returns the photo row to sample, or interior 0..1 (top..bottom of the opening) when the row is inside the mouth.
    /// </summary>
    private static (double SourceY, double Interior) SourceRow(double y, MouthGeometry mouth, double drop)
    {
        var down = drop * 0.75;
        var up = drop * 0.25;
        var gapBelow = down / (1 + down / mouth.JawDepth);
        var gapAbove = up / (1 + up / mouth.UpperDepth);
        if (y >= mouth.Y - gapAbove && y < mouth.Y + gapBelow)
        {
            var span = Math.Max(0.5, gapAbove + gapBelow);
            return (0, (y - (mouth.Y - gapAbove)) / span);
        }

        if (y >= mouth.Y)
        {
            var depth = (y - mouth.Y) / mouth.JawDepth;
            return (depth >= 1 ? y : y - down * (1 - depth), -1);
        }

        var height = (mouth.Y - y) / mouth.UpperDepth;
        return (height >= 1 ? y : y + up * (1 - height), -1);
    }

    private static byte InteriorLuma(double interior)
    {
        var fromCenter = Math.Abs(interior * 2 - 1);
        return (byte)(36 + 44 * fromCenter * fromCenter * fromCenter);
    }

    private static byte SampleLuma(byte[] src, int x, double y)
    {
        var y0 = Math.Clamp((int)Math.Floor(y), 0, Height - 1);
        var y1 = Math.Min(Height - 1, y0 + 1);
        var f = y - Math.Floor(y);
        return (byte)Math.Round(src[y0 * Width + x] * (1 - f) + src[y1 * Width + x] * f);
    }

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

    private readonly record struct MouthGeometry(double X, double Y, double HalfWidth, double JawDepth, double UpperDepth, double MaxOpen);

    private sealed record PhotoSettings(CropSettings? Crop, MouthSettings? Mouth);

    private sealed record CropSettings(int X, int Y, int Width, int Height);

    private sealed record MouthSettings(double X, double Y, double Width, double JawDepth, double UpperDepth, double MaxOpen);
}
