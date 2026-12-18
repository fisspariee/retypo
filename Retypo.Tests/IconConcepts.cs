using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Drawing.Text;
using System.IO;

/// <summary>Icon concepts for choosing a logo: renders one comparison sheet.</summary>
internal static class IconConcepts
{
    private static readonly Color Ink = Color.FromArgb(28, 28, 28);
    private static readonly Color Grey = Color.FromArgb(140, 140, 140);
    private static readonly Color Paper = Color.FromArgb(246, 246, 246);

    private delegate void Painter(Graphics g, float s); // draws in a 0..s square

    private static readonly (string name, Painter paint)[] Concepts =
    {
        ("1  Зеркало R | Я", Mirror),
        ("2  Разрез R / Я", Split),
        ("3  Две клавиши", TwoKeys),
        ("4  Волна → линия", Squiggle),
        ("5  Курсор-искра", CursorSpark),
        ("6  R с волной (сейчас)", (g, s) => Retypo.AppIcon.Draw(g, new RectangleF(0, 0, s, s), true)),
    };

    public static void Render(string dir)
    {
        Directory.CreateDirectory(dir);
        int cols = 3, cellW = 600, cellH = 420;
        using var sheet = new Bitmap(cols * cellW, 2 * cellH);
        using var g = Graphics.FromImage(sheet);
        g.Clear(Color.FromArgb(233, 232, 234));
        g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
        using var labelFont = new Font("Segoe UI Variable Display Semib", 20, GraphicsUnit.Pixel);
        for (int i = 0; i < Concepts.Length; i++)
        {
            int cx = (i % cols) * cellW, cy = (i / cols) * cellH;
            using (var card = Rounded(new RectangleF(cx + 14, cy + 14, cellW - 28, cellH - 28), 24))
                g.FillPath(Brushes.White, card);
            g.DrawString(Concepts[i].name, labelFont, new SolidBrush(Color.FromArgb(25, 25, 25)), cx + 40, cy + 34);
            Draw(g, Concepts[i].paint, cx + 40, cy + 90, 256);
            // small sizes on light and dark strips, as in the taskbar
            int sx = cx + 330;
            using (var dark = Rounded(new RectangleF(sx - 14, cy + 250, 230, 110), 16))
                g.FillPath(new SolidBrush(Color.FromArgb(32, 32, 32)), dark);
            int x = sx;
            foreach (var size in new[] { 64, 32, 16 })
            {
                Draw(g, Concepts[i].paint, x, cy + 100 + (64 - size) / 2, size);
                Draw(g, Concepts[i].paint, x, cy + 272 + (64 - size) / 2, size);
                x += size + 22;
            }
            using (var single = new Bitmap(512, 512))
            {
                using var sg = Graphics.FromImage(single);
                Draw(sg, Concepts[i].paint, 0, 0, 512);
                single.Save(Path.Combine(dir, $"concept_{i + 1}.png"), ImageFormat.Png);
            }
        }
        sheet.Save(Path.Combine(dir, "concepts.png"), ImageFormat.Png);
        Console.WriteLine(Path.Combine(dir, "concepts.png"));
    }

    // Each icon is rendered into its own bitmap at its real size, so small sizes look as they will in the tray.
    private static void Draw(Graphics target, Painter p, int x, int y, int size)
    {
        using var bmp = new Bitmap(size, size);
        using (var g = Graphics.FromImage(bmp))
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.PixelOffsetMode = PixelOffsetMode.HighQuality;
            g.TextRenderingHint = TextRenderingHint.AntiAlias;
            p(g, size);
        }
        target.DrawImage(bmp, x, y, size, size);
    }

    // ------------------------------------------------------------ helpers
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

    private static GraphicsPath Tile(float s) => Rounded(new RectangleF(s * 0.02f, s * 0.02f, s * 0.96f, s * 0.96f), s * 0.24f);

    private static void InkTile(Graphics g, float s)
    {
        using var tile = Tile(s);
        using (var b = new LinearGradientBrush(new RectangleF(0, 0, s, s), Color.FromArgb(48, 48, 48), Ink, LinearGradientMode.Vertical))
            g.FillPath(b, tile);
        if (s >= 32)
        {
            var clip = g.Clip;
            g.SetClip(tile, CombineMode.Intersect);
            using var band = new SolidBrush(Color.FromArgb(16, 255, 255, 255));
            g.FillPolygon(band, new[] { new PointF(s * 0.3f, 0), new PointF(s * 0.62f, 0), new PointF(s * 0.3f, s), new PointF(-s * 0.02f, s) });
            g.Clip = clip;
        }
        using var rim = new Pen(Color.FromArgb(60, 255, 255, 255), Math.Max(1f, s / 128f));
        g.DrawPath(rim, tile);
    }

    private static GraphicsPath Glyph(string text, float s, float em, PointF center, bool bold = true)
    {
        var family = new FontFamily(FontExists("Bahnschrift") ? "Bahnschrift" : "Segoe UI");
        var path = new GraphicsPath(FillMode.Winding); // variable fonts have overlapping contours
        using var sf = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center };
        path.AddString(text, family, (int)(bold ? FontStyle.Bold : FontStyle.Regular), em * s, center, sf);
        // centre on the ink, not the font box
        var b = path.GetBounds();
        using var m = new Matrix();
        m.Translate(center.X - (b.X + b.Width / 2), center.Y - (b.Y + b.Height / 2));
        path.Transform(m);
        return path;
    }

    private static bool FontExists(string name)
    {
        using var f = new Font(name, 10);
        return f.Name == name;
    }

    // ------------------------------------------------------------ 1: R and its mirror Я with a cursor between
    private static void Mirror(Graphics g, float s)
    {
        InkTile(g, s);
        float em = s < 24 ? 0.62f : 0.5f;
        using var r = Glyph("R", s, em, new PointF(s * 0.31f, s * 0.5f));
        using var ya = (GraphicsPath)r.Clone();
        using (var m = new Matrix(-1, 0, 0, 1, s, 0)) ya.Transform(m); // mirror around the middle: R becomes Я
        g.FillPath(Brushes.White, r);
        using (var b = new SolidBrush(Grey)) g.FillPath(b, ya);
        if (s >= 24)
        {
            using var pen = new Pen(Color.White, s * 0.03f) { StartCap = LineCap.Round, EndCap = LineCap.Round };
            g.DrawLine(pen, s * 0.5f, s * 0.24f, s * 0.5f, s * 0.76f);
        }
    }

    // ------------------------------------------------------------ 2: tile cut diagonally, R on ink, Я on paper
    private static void Split(Graphics g, float s)
    {
        using var tile = Tile(s);
        var clip = g.Clip;
        g.SetClip(tile, CombineMode.Intersect);
        g.FillRectangle(new SolidBrush(Paper), 0, 0, s, s);
        using (var dark = new GraphicsPath())
        {
            dark.AddPolygon(new[] { new PointF(0, 0), new PointF(s * 1.0f, 0), new PointF(0, s * 1.0f) });
            g.FillPath(new SolidBrush(Ink), dark);
        }
        g.Clip = clip;
        using (var rim = new Pen(Color.FromArgb(50, 0, 0, 0), Math.Max(1f, s / 128f))) g.DrawPath(rim, tile);
        float em = s < 24 ? 0.5f : 0.36f;
        using var r = Glyph("R", s, em, new PointF(s * 0.34f, s * 0.34f));
        using var ya = Glyph("Я", s, em, new PointF(s * 0.67f, s * 0.67f));
        g.FillPath(Brushes.White, r);
        g.FillPath(new SolidBrush(Ink), ya);
    }

    // ------------------------------------------------------------ 3: two key caps, the front one shows Я, the back one R
    private static void TwoKeys(Graphics g, float s)
    {
        InkTile(g, s);
        float k = s * 0.42f, rad = s * 0.09f;
        var back = new RectangleF(s * 0.17f, s * 0.17f, k, k);
        var front = new RectangleF(s * 0.40f, s * 0.38f, k, k);
        using (var p = Rounded(new RectangleF(back.X, back.Y + s * 0.035f, k, k), rad)) g.FillPath(new SolidBrush(Color.FromArgb(70, 70, 70)), p);
        using (var p = Rounded(back, rad)) g.FillPath(new SolidBrush(Color.FromArgb(105, 105, 105)), p);
        using (var p = Rounded(new RectangleF(front.X, front.Y + s * 0.035f, k, k), rad)) g.FillPath(new SolidBrush(Color.FromArgb(190, 190, 190)), p);
        using (var p = Rounded(front, rad)) g.FillPath(Brushes.White, p);
        if (s >= 24)
        {
            using var r = Glyph("R", s, 0.24f, new PointF(back.X + k * 0.42f, back.Y + k * 0.44f));
            g.FillPath(new SolidBrush(Color.FromArgb(225, 225, 225)), r);
        }
        using var ya = Glyph("Я", s, s < 24 ? 0.34f : 0.27f, new PointF(front.X + k / 2, front.Y + k / 2));
        g.FillPath(new SolidBrush(Ink), ya);
    }

    // ------------------------------------------------------------ 4: spell-check squiggle that becomes a straight line, cursor at the end
    private static void Squiggle(Graphics g, float s)
    {
        InkTile(g, s);
        float y = s * 0.55f, amp = s * (s < 24 ? 0.1f : 0.075f), x1 = s * 0.18f, xm = s * 0.52f, x2 = s * 0.74f;
        var pts = new List<PointF>();
        for (float x = x1; x <= xm + 0.01f; x += s / 200f)
            pts.Add(new PointF(x, y - amp * (float)Math.Sin((x - x1) / (xm - x1) * 4 * Math.PI)));
        pts.Add(new PointF(x2, y));
        using (var pen = new Pen(Color.White, s * (s < 24 ? 0.12f : 0.075f)) { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round })
            g.DrawLines(pen, pts.ToArray());
        // text cursor at the end of the fixed line
        using var cur = new Pen(Color.FromArgb(150, 150, 150), s * (s < 24 ? 0.1f : 0.06f)) { StartCap = LineCap.Round, EndCap = LineCap.Round };
        g.DrawLine(cur, s * 0.83f, s * 0.33f, s * 0.83f, s * 0.71f);
    }

    // ------------------------------------------------------------ 5: text cursor (I-beam) with a spark
    private static void CursorSpark(Graphics g, float s)
    {
        InkTile(g, s);
        float sw = s * (s < 24 ? 0.12f : 0.085f), cx = s * 0.42f;
        using var pen = new Pen(Color.White, sw) { StartCap = LineCap.Round, EndCap = LineCap.Round };
        g.DrawLine(pen, cx, s * 0.26f, cx, s * 0.74f);
        using var capPen = new Pen(Color.White, sw * 0.8f) { StartCap = LineCap.Round, EndCap = LineCap.Round };
        g.DrawLine(capPen, cx - s * 0.1f, s * 0.24f, cx + s * 0.1f, s * 0.24f);
        g.DrawLine(capPen, cx - s * 0.1f, s * 0.76f, cx + s * 0.1f, s * 0.76f);
        if (s < 24) return;
        float c = s * 0.105f;
        var pc = new PointF(s * 0.68f, s * 0.36f);
        using var spark = new GraphicsPath();
        spark.AddPolygon(new[]
        {
            new PointF(pc.X, pc.Y - c * 1.6f), new PointF(pc.X + c * 0.3f, pc.Y - c * 0.3f), new PointF(pc.X + c * 1.6f, pc.Y),
            new PointF(pc.X + c * 0.3f, pc.Y + c * 0.3f), new PointF(pc.X, pc.Y + c * 1.6f), new PointF(pc.X - c * 0.3f, pc.Y + c * 0.3f),
            new PointF(pc.X - c * 1.6f, pc.Y), new PointF(pc.X - c * 0.3f, pc.Y - c * 0.3f),
        });
        g.FillPath(new SolidBrush(Color.FromArgb(170, 170, 170)), spark);
        var p2 = new PointF(s * 0.72f, s * 0.62f);
        float c2 = c * 0.5f;
        using var dot = new GraphicsPath();
        dot.AddPolygon(new[]
        {
            new PointF(p2.X, p2.Y - c2 * 1.6f), new PointF(p2.X + c2 * 0.3f, p2.Y - c2 * 0.3f), new PointF(p2.X + c2 * 1.6f, p2.Y),
            new PointF(p2.X + c2 * 0.3f, p2.Y + c2 * 0.3f), new PointF(p2.X, p2.Y + c2 * 1.6f), new PointF(p2.X - c2 * 0.3f, p2.Y + c2 * 0.3f),
            new PointF(p2.X - c2 * 1.6f, p2.Y), new PointF(p2.X - c2 * 0.3f, p2.Y - c2 * 0.3f),
        });
        g.FillPath(Brushes.White, dot);
    }
}
