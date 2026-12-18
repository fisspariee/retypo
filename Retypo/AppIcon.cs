using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;

namespace Retypo;

/// <summary>
/// The app logo, drawn in code so the tray, the window and app.ico always match.
/// A charcoal squircle with the same soft diagonal bands as the dashboard's "ink" cards, and a white
/// letter R whose stem is a text cursor (I-beam): "re-type".
/// </summary>
internal static class AppIcon
{
    public static void Draw(Graphics g, RectangleF r, bool enabled)
    {
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.PixelOffsetMode = PixelOffsetMode.HighQuality;
        float w = r.Width, x0 = r.X, y0 = r.Y;
        PointF P(float fx, float fy) => new(x0 + fx * w, y0 + fy * w);
        bool small = w < 24;

        // Background: ink squircle with soft bands and a thin rim (visible on dark taskbars too).
        var ink = enabled ? Color.FromArgb(30, 30, 30) : Color.FromArgb(120, 120, 120);
        var bg = small ? new RectangleF(x0, y0, w, w) : new RectangleF(x0 + w * 0.02f, y0 + w * 0.02f, w * 0.96f, w * 0.96f);
        using (var path = Theme.Rounded(bg, w * 0.24f))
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

        // The R: an I-beam stem with caps, a bowl and a leg.
        bool wave = w >= 32;                        // typo squiggle under the letter
        float sw = w * (small ? 0.12f : 0.082f);   // stroke width
        float dx = 0.03f;                           // optical centring
        float dy = wave ? -0.045f : 0f;
        float stemX = 0.37f + dx, top = 0.25f + dy, bottom = 0.73f + dy, bowlY = 0.51f + dy;
        var white = Color.FromArgb(enabled ? 255 : 235, 255, 255, 255);
        using var pen = new Pen(white, sw) { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round };

        // cursor caps (the little serifs of an I-beam)
        float cap = small ? 0.11f : 0.095f;
        using (var capPen = new Pen(white, sw * 0.72f) { StartCap = LineCap.Round, EndCap = LineCap.Round })
        {
            g.DrawLine(capPen, P(stemX - cap, top), P(stemX + cap * 0.55f, top));
            g.DrawLine(capPen, P(stemX - cap, bottom), P(stemX + cap, bottom));
        }
        using (var stemPen = new Pen(white, sw)) g.DrawLine(stemPen, P(stemX, top), P(stemX, bottom));

        // bowl
        float bowlR = (bowlY - top) / 2;
        using (var bowl = new GraphicsPath())
        {
            bowl.AddLine(P(stemX, top), P(0.53f + dx, top));
            bowl.AddArc(x0 + (0.53f + dx - bowlR) * w, y0 + top * w, bowlR * 2 * w, bowlR * 2 * w, -90, 180);
            bowl.AddLine(P(0.53f + dx, bowlY), P(stemX, bowlY));
            g.DrawPath(pen, bowl);
        }
        // leg
        g.DrawLine(pen, P(0.50f + dx, bowlY), P(0.68f + dx, bottom));

        if (!wave) return;
        // Grey spell-check squiggle that turns straight: the typo gets fixed.
        float wy = 0.83f, amp = 0.024f, x1 = 0.27f + dx, xm = 0.52f + dx, x2 = 0.70f + dx;
        var pts = new List<PointF>();
        for (float x = x1; x <= xm + 0.0001f; x += 0.01f)
            pts.Add(P(x, wy + amp * (float)Math.Sin((x - x1) / 0.0625f * Math.PI)));
        using (var wpen = new Pen(Color.FromArgb(enabled ? 150 : 200, 255, 255, 255), w * 0.045f) { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round })
        {
            pts.Add(P(x2, pts[^1].Y / w - y0 / w)); // straight part, one stroke so the halves don't overlap
            g.DrawLines(wpen, pts.ToArray());
        }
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
