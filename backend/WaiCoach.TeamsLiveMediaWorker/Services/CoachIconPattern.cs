using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Text;
using System.Runtime.Versioning;

namespace WaiCoach.TeamsLiveMediaWorker.Services;

/// <summary>
/// Static 640x360 NV12 icon sent to Teams. No face and no color bars.
/// </summary>
public sealed class CoachIconPattern
{
    public const int Width = OutgoingVideoSocketSettings.Width;
    public const int Height = OutgoingVideoSocketSettings.Height;

    private static readonly Lazy<byte[]> Frame = new(CreateFrame);

    private int _frameIndex;

    public int FrameIndex => _frameIndex;

    public string Style => "AI COACH";

    public byte[] NextNv12()
    {
        _frameIndex++;
        return (byte[])Frame.Value.Clone();
    }

    private static byte[] CreateFrame()
    {
        var nv12 = new byte[Width * Height * 3 / 2];
        Fill(nv12, y: 32, u: 128, v: 140);
        if (OperatingSystem.IsWindows())
        {
            try
            {
                DrawLabel(nv12);
            }
            catch (Exception)
            {
                // A solid frame still replaces the color bars if text drawing fails.
            }
        }

        return nv12;
    }

    [SupportedOSPlatform("windows")]
    private static void DrawLabel(byte[] nv12)
    {
        using var bmp = new Bitmap(Width, Height, System.Drawing.Imaging.PixelFormat.Format24bppRgb);
        using (var g = Graphics.FromImage(bmp))
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
            g.Clear(Color.FromArgb(18, 32, 64));
            using var circle = new SolidBrush(Color.FromArgb(21, 78, 196));
            g.FillEllipse(circle, 220, 70, 200, 200);
            using var font = new Font("Segoe UI", 36, FontStyle.Bold, GraphicsUnit.Pixel);
            using var brush = new SolidBrush(Color.White);
            var size = g.MeasureString("AI COACH", font);
            g.DrawString("AI COACH", font, brush, (Width - size.Width) / 2, 290);
        }

        CopyBgrToNv12(bmp, nv12);
    }

    [SupportedOSPlatform("windows")]
    private static void CopyBgrToNv12(Bitmap bmp, byte[] nv12)
    {
        var data = bmp.LockBits(
            new Rectangle(0, 0, Width, Height),
            System.Drawing.Imaging.ImageLockMode.ReadOnly,
            bmp.PixelFormat);
        try
        {
            var stride = data.Stride;
            var bgr = new byte[stride * Height];
            System.Runtime.InteropServices.Marshal.Copy(data.Scan0, bgr, 0, bgr.Length);
            for (var y = 0; y < Height; y++)
            {
                for (var x = 0; x < Width; x++)
                {
                    var p = y * stride + x * 3;
                    int b = bgr[p], g = bgr[p + 1], r = bgr[p + 2];
                    nv12[y * Width + x] = (byte)Math.Clamp(16 + ((66 * r + 129 * g + 25 * b + 128) >> 8), 0, 255);
                }
            }

            var ySize = Width * Height;
            for (var y = 0; y < Height; y += 2)
            {
                for (var x = 0; x < Width; x += 2)
                {
                    int r = 0, g = 0, b = 0;
                    for (var dy = 0; dy < 2; dy++)
                    {
                        for (var dx = 0; dx < 2; dx++)
                        {
                            var p = (y + dy) * stride + (x + dx) * 3;
                            b += bgr[p];
                            g += bgr[p + 1];
                            r += bgr[p + 2];
                        }
                    }

                    r /= 4;
                    g /= 4;
                    b /= 4;
                    var uv = ySize + (y / 2) * Width + x;
                    nv12[uv] = (byte)Math.Clamp(128 + ((-38 * r - 74 * g + 112 * b + 128) >> 8), 0, 255);
                    nv12[uv + 1] = (byte)Math.Clamp(128 + ((112 * r - 94 * g - 18 * b + 128) >> 8), 0, 255);
                }
            }
        }
        finally
        {
            bmp.UnlockBits(data);
        }
    }

    private static void Fill(byte[] nv12, byte y, byte u, byte v)
    {
        var ySize = Width * Height;
        Array.Fill(nv12, y, 0, ySize);
        for (var i = ySize; i < nv12.Length; i += 2)
        {
            nv12[i] = u;
            nv12[i + 1] = v;
        }
    }
}
