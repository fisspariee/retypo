using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;

namespace Retypo;

/// <summary>
/// The app logo, drawn in code so the tray, the window and app.ico always match:
/// a blue-violet squircle with a white keyboard key, a check mark on it and a small spark.
/// </summary>
internal static class AppIcon
{
    public static void Draw(Graphics g, RectangleF r, bool enabled)
    {
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.PixelOffsetMode = PixelOffsetMode.HighQuality;
        float w = r.Width, x0 = r.X, y0 = r.Y;
        PointF P(float fx, float fy) => new(x0 + fx * w, y0 + fy * w);
        RectangleF R(float fx, float fy, float fw, float fh) => new(x0 + fx * w, y0 + fy * w, fw * w, fh * w);
        bool small = w < 24;

        // Background squircle with a diagonal gradient.
        var c1 = enabled ? Color.FromArgb(77, 141, 255) : Color.FromArgb(160, 160, 160);
        var c2 = enabled ? Color.FromArgb(139, 92, 246) : Color.FromArgb(105, 105, 105);
        var bg = small ? R(0, 0, 1, 1) : R(0.02f, 0.02f, 0.96f, 0.96f);
        using (var path = Theme.Rounded(bg, w * 0.23f))
        using (var brush = new LinearGradientBrush(bg, c1, c2, LinearGradientMode.ForwardDiagonal))
        {
            g.FillPath(brush, path);
            if (!small)
            {
                // soft light from the top
                var top = new RectangleF(bg.X, bg.Y, bg.Width, bg.Height * 0.55f);
                var brushRect = RectangleF.Inflate(top, 0, 2); // avoids a seam line at the gradient edge
                using var shine = new LinearGradientBrush(brushRect, Color.FromArgb(60, 255, 255, 255), Color.FromArgb(0, 255, 255, 255), LinearGradientMode.Vertical);
                var clip = g.Clip;
                g.SetClip(path);
                g.FillRectangle(shine, new RectangleF(top.X, top.Y, top.Width, top.Height - 1));
                g.Clip = clip;
            }
        }

        // Keyboard key: white top with a lighter "side" under it.
        float kx = small ? 0.17f : 0.2f, ky = small ? 0.2f : 0.25f, kw = small ? 0.66f : 0.6f, kh = small ? 0.58f : 0.5f;
        using (var side = Theme.Rounded(R(kx, ky + (small ? 0.06f : 0.055f), kw, kh), w * 0.12f))
        using (var b = new SolidBrush(enabled ? Color.FromArgb(200, 210, 255) : Color.FromArgb(205, 205, 205)))
            g.FillPath(b, side);
        using (var cap = Theme.Rounded(R(kx, ky, kw, kh), w * 0.12f))
        using (var b = new SolidBrush(Color.White))
            g.FillPath(b, cap);

        // Check mark on the key.
        var checkColor = enabled ? Color.FromArgb(104, 108, 250) : Color.FromArgb(120, 120, 120);
        float cy = ky + kh * 0.5f;
        using (var pen = new Pen(checkColor, w * (small ? 0.11f : 0.085f)) { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round })
            g.DrawLines(pen, new[] { P(0.355f, cy + 0.005f), P(0.46f, cy + 0.1f), P(0.65f, cy - 0.1f) });

        if (small) return;
        // Spark at the top right corner of the key.
        float s = w * 0.085f;
        var c = P(0.79f, 0.2f);
        using var spark = new GraphicsPath();
        spark.AddPolygon(new[]
        {
            new PointF(c.X, c.Y - s * 1.5f), new PointF(c.X + s * 0.32f, c.Y - s * 0.32f), new PointF(c.X + s * 1.5f, c.Y),
            new PointF(c.X + s * 0.32f, c.Y + s * 0.32f), new PointF(c.X, c.Y + s * 1.5f), new PointF(c.X - s * 0.32f, c.Y + s * 0.32f),
            new PointF(c.X - s * 1.5f, c.Y), new PointF(c.X - s * 0.32f, c.Y - s * 0.32f),
        });
        using (var glow = new SolidBrush(Color.FromArgb(enabled ? 255 : 230, 255, 255, 255))) g.FillPath(glow, spark);
    }

    public static void Draw(Graphics g, Rectangle r, bool enabled) => Draw(g, (RectangleF)r, enabled);

    public static Bitmap Render(int size, bool enabled)
    {
        var bmp = new Bitmap(size, size, PixelFormat.Format32bppArgb);
        using var g = Graphics.FromImage(bmp);
        g.Clear(Color.Transparent);
        Draw(g, new RectangleF(0, 0, size, size), enabled);
        return bmp;
    }

    /// <summary>Writes a multi-size .ico (PNG entries) for the exe.</summary>
    public static void SaveIco(string path, bool enabled = true)
    {
        int[] sizes = { 16, 20, 24, 32, 40, 48, 64, 96, 128, 256 };
        var images = new List<byte[]>();
        foreach (var size in sizes)
        {
            using var bmp = Render(size, enabled);
            using var ms = new MemoryStream();
            bmp.Save(ms, ImageFormat.Png);
            images.Add(ms.ToArray());
        }
        using var fs = File.Create(path);
        using var bw = new BinaryWriter(fs);
        bw.Write((short)0); bw.Write((short)1); bw.Write((short)sizes.Length);
        int offset = 6 + 16 * sizes.Length;
        for (int i = 0; i < sizes.Length; i++)
        {
            bw.Write((byte)(sizes[i] >= 256 ? 0 : sizes[i]));
            bw.Write((byte)(sizes[i] >= 256 ? 0 : sizes[i]));
            bw.Write((byte)0); bw.Write((byte)0);
            bw.Write((short)1); bw.Write((short)32);
            bw.Write(images[i].Length);
            bw.Write(offset);
            offset += images[i].Length;
        }
        foreach (var img in images) bw.Write(img);
    }
}
