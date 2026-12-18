using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;

namespace Retypo;

/// <summary>
/// The app logo (shared by the app and the installer), drawn in code so the tray, the window and app.ico always match.
/// A charcoal squircle (like the dashboard's "ink" cards) with a white R, its mirror image Я in grey
/// (the EN/RU layout mix-up the app fixes) and a text cursor between them; underneath, a spell-check
/// squiggle that straightens into a line (the typo gets fixed). Small sizes keep only R|Я.
/// </summary>
internal static class AppIcon
{
    private static readonly FontFamily LetterFamily = PickFamily();

    private static FontFamily PickFamily()
    {
        foreach (var name in new[] { "Bahnschrift", "Segoe UI" })
            try { return new FontFamily(name); } catch { /* not installed */ }
        return FontFamily.GenericSansSerif;
    }

    public static void Draw(Graphics g, RectangleF r, bool enabled)
    {
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.PixelOffsetMode = PixelOffsetMode.HighQuality;
        float w = r.Width, x0 = r.X, y0 = r.Y;
        PointF P(float fx, float fy) => new(x0 + fx * w, y0 + fy * w);
        bool small = w < 24, wave = w >= 32;

        // Background: ink squircle with soft bands and a thin rim (visible on dark taskbars too).
        var ink = enabled ? Color.FromArgb(30, 30, 30) : Color.FromArgb(120, 120, 120);
        var bg = small ? new RectangleF(x0, y0, w, w) : new RectangleF(x0 + w * 0.02f, y0 + w * 0.02f, w * 0.96f, w * 0.96f);
        using (var path = Rounded(bg, w * 0.24f))
        {
            using (var b = new LinearGradientBrush(bg, Lift(ink, 18), ink, LinearGradientMode.Vertical)) g.FillPath(b, path);
            if (!small)
            {
                var clip = g.Clip;
                g.SetClip(path, CombineMode.Intersect);
                using (var band = new SolidBrush(Color.FromArgb(16, 255, 255, 255)))
                {
                    g.FillPolygon(band, new[] { P(0.30f, 0), P(0.62f, 0), P(0.30f, 1), P(-0.02f, 1) });
                    g.FillPolygon(band, new[] { P(0.80f, 0), P(1.02f, 0), P(0.70f, 1), P(0.48f, 1) });
                }
                g.Clip = clip;
            }
            using var rim = new Pen(Color.FromArgb(enabled ? 70 : 40, 255, 255, 255), Math.Max(1f, w / 128f));
            g.DrawPath(rim, path);
        }

        var white = Color.FromArgb(enabled ? 255 : 240, 255, 255, 255);
        var grey = enabled ? Color.FromArgb(150, 150, 150) : Color.FromArgb(200, 200, 200);

        // R and its mirror image, centred on the cursor.
        float cy = wave ? 0.44f : 0.5f, em = small ? 0.6f : wave ? 0.46f : 0.52f, gap = small ? 0.035f : 0.06f;
        using (var rPath = new GraphicsPath(FillMode.Winding)) // Bahnschrift is a variable font with overlapping contours
        {
            using var sf = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center };
            rPath.AddString("R", LetterFamily, (int)FontStyle.Bold, em * w, new PointF(0, 0), sf);
            var b = rPath.GetBounds();
            using (var m = new Matrix())
            {
                // right edge of the R sits just left of the middle line
                m.Translate(x0 + w * (0.5f - gap) - b.Right, y0 + w * cy - (b.Y + b.Height / 2));
                rPath.Transform(m);
            }
            using var mirror = (GraphicsPath)rPath.Clone();
            using (var m = new Matrix(-1, 0, 0, 1, 2 * (x0 + w * 0.5f), 0)) mirror.Transform(m);
            using (var wb = new SolidBrush(white)) g.FillPath(wb, rPath);
            using (var gb = new SolidBrush(grey)) g.FillPath(gb, mirror);

            if (!small)
            {
                var letters = rPath.GetBounds();
                using var cursor = new Pen(white, Math.Max(1.2f, w * 0.028f)) { StartCap = LineCap.Round, EndCap = LineCap.Round };
                g.DrawLine(cursor, x0 + w * 0.5f, letters.Top - w * 0.04f, x0 + w * 0.5f, letters.Bottom + w * 0.04f);
            }
        }

        if (!wave) return;
        // Squiggle under the R that straightens into a line under the Я.
        float wy = 0.78f, amp = 0.03f, x1 = 0.2f, xm = 0.5f, x2 = 0.8f;
        var pts = new List<PointF>();
        for (float x = x1; x <= xm + 0.0001f; x += 0.01f)
            pts.Add(P(x, wy - amp * (float)Math.Sin((x - x1) / (xm - x1) * 4 * Math.PI)));
        pts.Add(P(x2, wy));
        using var wpen = new Pen(white, w * 0.05f) { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round };
        g.DrawLines(wpen, pts.ToArray());
    }

    private static GraphicsPath Rounded(RectangleF r, float radius)
    {
        var p = new GraphicsPath();
        float d = radius * 2;
        p.AddArc(r.X, r.Y, d, d, 180, 90);
        p.AddArc(r.Right - d, r.Y, d, d, 270, 90);
        p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
        p.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
        p.CloseFigure();
        return p;
    }

    private static Color Lift(Color c, int d) => Color.FromArgb(Math.Min(255, c.R + d), Math.Min(255, c.G + d), Math.Min(255, c.B + d));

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
