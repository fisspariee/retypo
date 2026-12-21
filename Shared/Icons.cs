using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Globalization;

namespace Retypo;

/// <summary>
/// Retypo's own line icons (shared by the app and the installer), drawn as vector paths so they stay sharp at any
/// scale instead of coming from the Segoe icon font. Each icon is drawn on a 24×24 grid with round caps and joins and
/// is described in a small subset of SVG path syntax: M L H V Q C A Z (absolute), plus "O cx cy r" for a circle and
/// "R x y w h r" for a rounded rectangle. A part that starts with "*" is filled instead of stroked.
/// </summary>
internal static class Icons
{
    public const string Home = "home", Settings = "settings", Keyboard = "keyboard", Ai = "ai", Blocked = "blocked",
        Edit = "edit", Info = "info", Help = "help", Globe = "globe", Clipboard = "clipboard", Bell = "bell", Power = "power",
        Clock = "clock", Font = "font", Languages = "languages", Add = "add", Close = "close", Minus = "minus",
        Delete = "delete", Up = "up", Down = "down", ChevronRight = "chevron-right", Open = "open", Folder = "folder",
        Code = "code", Shield = "shield", Lock = "lock", Undo = "undo", Check = "check", Error = "error", App = "app",
        Key = "key", Play = "play", Refresh = "refresh", View = "view", Hide = "hide", Heart = "heart", Cursor = "cursor",
        Wand = "wand", TrendUp = "trend-up", TrendDown = "trend-down", Download = "download", Person = "person";

    private static readonly Dictionary<string, string[]> Source = new()
    {
        [Home] = new[] { "M3.5 11.5 L12 4.5 L20.5 11.5", "M5.5 10 V18.5 Q5.5 20 7 20 H17 Q18.5 20 18.5 18.5 V10",
            "M10 20 V16 Q10 14 12 14 Q14 14 14 16 V20" },
        // Two sliders: "how Retypo behaves" rather than a machine gear.
        [Settings] = new[] { "M4 8 H12", "M18 8 H20", "O 15 8 2.6", "M4 16 H6", "M12 16 H20", "O 9 16 2.6" },
        [Keyboard] = new[] { "R 2.5 6 19 12.5 3", "*O 7.5 10.2 1.15", "*O 12 10.2 1.15", "*O 16.5 10.2 1.15",
            "M8.5 14.5 H15.5" },
        // A large four-point spark with a small one: the AI services.
        [Ai] = new[] { "M10.5 4.5 Q11.3 10.7 17.5 11.5 Q11.3 12.3 10.5 18.5 Q9.7 12.3 3.5 11.5 Q9.7 10.7 10.5 4.5 Z",
            "M18 3 Q18.3 5.7 21 6 Q18.3 6.3 18 9 Q17.7 6.3 15 6 Q17.7 5.7 18 3 Z", "*O 18.5 18.5 1.3" },
        // A wand with a spark at its tip: fix the text.
        [Wand] = new[] { "M4 20 L13.5 10.5", "M16.5 3.5 Q16.9 6.6 20 7 Q16.9 7.4 16.5 10.5 Q16.1 7.4 13 7 Q16.1 6.6 16.5 3.5 Z",
            "M7 4 V7", "M5.5 5.5 H8.5", "*O 20 15 1.2" },
        [Blocked] = new[] { "O 12 12 8.5", "M6 18 L18 6" },
        [Edit] = new[] { "M15.5 4.5 L19.5 8.5 L9 19 L4.5 19.5 L5 15 Z", "M13 7 L17 11" },
        [Info] = new[] { "O 12 12 8.5", "M12 11 V16.5", "*O 12 7.7 1.15" },
        [Help] = new[] { "O 12 12 8.5", "M9.5 9.5 Q9.5 7 12 7 Q14.5 7 14.5 9.2 Q14.5 11 12 12 V13.2", "*O 12 16.6 1.15" },
        [Globe] = new[] { "O 12 12 8.5", "M12 3.5 Q7 12 12 20.5 Q17 12 12 3.5 Z", "M3.5 12 H20.5" },
        [Clipboard] = new[] { "M9 5 H7.5 Q5.5 5 5.5 7 V19 Q5.5 21 7.5 21 H16.5 Q18.5 21 18.5 19 V7 Q18.5 5 16.5 5 H15",
            "R 9 3 6 4 1.5", "M9 12 H15", "M9 15.5 H13" },
        [Bell] = new[] { "M6.5 16.5 V11 Q6.5 5.5 12 5.5 Q17.5 5.5 17.5 11 V16.5", "M4.5 17 H19.5", "M10 20 Q12 21.5 14 20",
            "M12 3.5 V5.5" },
        [Power] = new[] { "M8 6.5 A7.5 7.5 0 1 0 16 6.5", "M12 3.5 V11" },
        [Clock] = new[] { "O 12 12 8.5", "M12 7.5 V12 L15 14" },
        // "Aa": capital letters.
        [Font] = new[] { "M3 19 L8.5 5 L14 19", "M5 14 H12", "O 18 16 2.8", "M20.8 13 V19" },
        // Two speech bubbles: languages.
        [Languages] = new[] { "R 3 9.5 12 8.5 2.5", "M6.5 18 V20.5 L9.5 18",
            "M9 9.5 V5.5 Q9 3.5 11 3.5 H19 Q21 3.5 21 5.5 V11 Q21 13 19 13 V15.5 L16.5 13 H15" },
        [Add] = new[] { "M12 5 V19", "M5 12 H19" },
        [Close] = new[] { "M7 7 L17 17", "M17 7 L7 17" },
        [Minus] = new[] { "M5.5 12 H18.5" },
        [Delete] = new[] { "M4 6.5 H20", "M9.5 6.5 V5 Q9.5 3.5 11 3.5 H13 Q14.5 3.5 14.5 5 V6.5",
            "M6 6.5 L7 19 Q7.1 20.5 8.5 20.5 H15.5 Q16.9 20.5 17 19 L18 6.5", "M10 10.5 V16.5", "M14 10.5 V16.5" },
        [Up] = new[] { "M6 15 L12 9 L18 15" },
        [Down] = new[] { "M6 9 L12 15 L18 9" },
        [ChevronRight] = new[] { "M9.5 6 L15.5 12 L9.5 18" },
        [Open] = new[] { "M10 5 H7 Q5 5 5 7 V17 Q5 19 7 19 H17 Q19 19 19 17 V14", "M13.5 5 H19 V10.5", "M19 5 L11 13" },
        [Folder] = new[] { "M3.5 7 Q3.5 5 5.5 5 H9.5 L11.5 7.5 H18.5 Q20.5 7.5 20.5 9.5 V17 Q20.5 19 18.5 19 H5.5 Q3.5 19 3.5 17 Z" },
        [Code] = new[] { "M9 4.5 Q6.5 4.5 6.5 7 V10 Q6.5 12 4.5 12 Q6.5 12 6.5 14 V17 Q6.5 19.5 9 19.5",
            "M15 4.5 Q17.5 4.5 17.5 7 V10 Q17.5 12 19.5 12 Q17.5 12 17.5 14 V17 Q17.5 19.5 15 19.5" },
        [Shield] = new[] { "M12 3.5 L19 6 V11.5 Q19 17.5 12 20.5 Q5 17.5 5 11.5 V6 Z", "M9 12 L11.2 14.2 L15.2 10" },
        [Lock] = new[] { "R 5 10.5 14 10 2.5", "M8 10.5 V8 Q8 4 12 4 Q16 4 16 8 V10.5", "M12 14.5 V16.5" },
        [Undo] = new[] { "M8.5 5 L4.5 9 L8.5 13", "M4.5 9 H14 Q19.5 9 19.5 14 Q19.5 19 14 19 H9" },
        [Check] = new[] { "M5 12.5 L9.8 17 L19 7.5" },
        [Error] = new[] { "O 12 12 8.5", "M12 7.5 V13", "*O 12 16.3 1.15" },
        [App] = new[] { "R 3.5 5 17 14 2.5", "M3.5 9 H20.5", "*O 6.5 7 0.9", "*O 9.2 7 0.9" },
        [Key] = new[] { "O 8 16 4", "M10.9 13.1 L19.5 4.5", "M16.5 7.5 L19 10", "M14 10 L16 12" },
        [Play] = new[] { "M8 5.8 Q8 4.5 9.2 5.2 L18.3 11.1 Q19.5 12 18.3 12.9 L9.2 18.8 Q8 19.5 8 18.2 Z" },
        [Refresh] = new[] { "M19.5 12 A7.5 7.5 0 1 1 12 4.5 Q15.2 4.5 17.5 6.8 L19.5 8.8", "M19.5 4.5 V8.8 H15.2" },
        [View] = new[] { "M2.5 12 Q12 2.5 21.5 12 Q12 21.5 2.5 12 Z", "O 12 12 3" },
        [Hide] = new[] { "M2.5 12 Q12 2.5 21.5 12 Q12 21.5 2.5 12 Z", "O 12 12 3", "M4.5 4.5 L19.5 19.5" },
        [Heart] = new[] { "M12 19.5 L5 12.5 Q3 10.5 3.5 8.2 Q4.2 5 7.5 5 Q10 5 12 7.5 Q14 5 16.5 5 Q19.8 5 20.5 8.2 Q21 10.5 19 12.5 Z" },
        // Lines of text with a caret after them: "the text where the cursor is".
        [Cursor] = new[] { "M3.5 8 H10", "M3.5 12 H9", "M3.5 16 H10", "M15.5 5 V19", "M13 4.5 Q15.5 4.5 15.5 6.5 Q15.5 4.5 18 4.5",
            "M13 19.5 Q15.5 19.5 15.5 17.5 Q15.5 19.5 18 19.5" },
        [TrendUp] = new[] { "M4 16 L9.5 10.5 L13 14 L20 7", "M15 7 H20 V12" },
        [TrendDown] = new[] { "M4 8 L9.5 13.5 L13 10 L20 17", "M15 17 H20 V12" },
        [Download] = new[] { "M12 4 V15", "M7.5 10.5 L12 15 L16.5 10.5", "M5 19.5 H19" },
        [Person] = new[] { "O 12 8 3.8", "M4.5 20 Q5.5 14 12 14 Q18.5 14 19.5 20" },
    };

    private sealed class Shape { public readonly GraphicsPath Stroke = new(), Fill = new(); }
    private static readonly Dictionary<string, Shape> Cache = new();

    public static bool Has(string? name) => name != null && Source.ContainsKey(name);

    /// <summary>Draws icon <paramref name="name"/> as a <paramref name="size"/>-pixel square centred in <paramref name="cell"/>.</summary>
    public static void Draw(Graphics g, string? name, RectangleF cell, Color color, float size, float stroke = 0)
    {
        if (name == null || !Source.ContainsKey(name) || size <= 0) return;
        if (!Cache.TryGetValue(name, out var shape)) Cache[name] = shape = Build(Source[name]);
        float scale = size / 24f;
        if (stroke <= 0) stroke = Math.Max(1.3f, size / 12.5f);
        // Whole-pixel origin: the same icon looks the same wherever it is drawn.
        float x = (float)Math.Round(cell.X + (cell.Width - size) / 2f), y = (float)Math.Round(cell.Y + (cell.Height - size) / 2f);
        var state = g.Save();
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.PixelOffsetMode = PixelOffsetMode.HighQuality;
        g.TranslateTransform(x, y);
        g.ScaleTransform(scale, scale);
        using (var pen = new Pen(color, stroke / scale) { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round })
            g.DrawPath(pen, shape.Stroke);
        using (var brush = new SolidBrush(color)) g.FillPath(brush, shape.Fill);
        g.Restore(state);
    }

    public static void Draw(Graphics g, string? name, Rectangle cell, Color color, int size) =>
        Draw(g, name, (RectangleF)cell, color, size);

    private static Shape Build(string[] parts)
    {
        var shape = new Shape();
        foreach (var part in parts)
        {
            bool fill = part.StartsWith("*", StringComparison.Ordinal);
            AddPath(fill ? shape.Fill : shape.Stroke, fill ? part.Substring(1) : part);
        }
        return shape;
    }

    private static void AddPath(GraphicsPath path, string d)
    {
        // Commands may touch their numbers ("L12 4"): give every letter a token of its own.
        var sb = new System.Text.StringBuilder(d.Length * 2);
        foreach (char ch in d) { if (char.IsLetter(ch)) sb.Append(' ').Append(ch).Append(' '); else sb.Append(ch == ',' ? ' ' : ch); }
        var t = sb.ToString().Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries);
        int i = 0;
        float N() => float.Parse(t[i++], NumberStyles.Float, CultureInfo.InvariantCulture);
        PointF cur = default;
        char cmd = 'M';
        while (i < t.Length)
        {
            if (char.IsLetter(t[i][0])) cmd = t[i++][0];
            switch (cmd)
            {
                case 'M': path.StartFigure(); cur = new PointF(N(), N()); cmd = 'L'; break;
                case 'L': { var p = new PointF(N(), N()); path.AddLine(cur, p); cur = p; break; }
                case 'H': { var p = new PointF(N(), cur.Y); path.AddLine(cur, p); cur = p; break; }
                case 'V': { var p = new PointF(cur.X, N()); path.AddLine(cur, p); cur = p; break; }
                case 'Q':
                {
                    var c = new PointF(N(), N()); var p = new PointF(N(), N());
                    path.AddBezier(cur, new PointF(cur.X + 2f / 3 * (c.X - cur.X), cur.Y + 2f / 3 * (c.Y - cur.Y)),
                        new PointF(p.X + 2f / 3 * (c.X - p.X), p.Y + 2f / 3 * (c.Y - p.Y)), p);
                    cur = p; break;
                }
                case 'C':
                {
                    var c1 = new PointF(N(), N()); var c2 = new PointF(N(), N()); var p = new PointF(N(), N());
                    path.AddBezier(cur, c1, c2, p); cur = p; break;
                }
                case 'A':
                {
                    float r = N(); N(); N(); bool large = N() != 0, sweep = N() != 0; var p = new PointF(N(), N());
                    Arc(path, cur, p, r, large, sweep); cur = p; break;
                }
                case 'Z': path.CloseFigure(); break;
                case 'O': { float cx = N(), cy = N(), r = N(); path.StartFigure(); path.AddEllipse(cx - r, cy - r, 2 * r, 2 * r); break; }
                case 'R':
                {
                    float x = N(), y = N(), w = N(), h = N(), r = N(), dd = 2 * r;
                    path.StartFigure();
                    path.AddArc(x, y, dd, dd, 180, 90);
                    path.AddArc(x + w - dd, y, dd, dd, 270, 90);
                    path.AddArc(x + w - dd, y + h - dd, dd, dd, 0, 90);
                    path.AddArc(x, y + h - dd, dd, dd, 90, 90);
                    path.CloseFigure();
                    break;
                }
                default: throw new FormatException("Unknown icon path command " + cmd);
            }
        }
    }

    /// <summary>SVG's endpoint arc (circular, no rotation) as a GDI+ centre arc.</summary>
    private static void Arc(GraphicsPath path, PointF a, PointF b, float r, bool large, bool sweep)
    {
        double dx = (a.X - b.X) / 2.0, dy = (a.Y - b.Y) / 2.0, d2 = dx * dx + dy * dy;
        if (d2 == 0) return;
        double rr = Math.Max(r, Math.Sqrt(d2));
        double k = Math.Sqrt(Math.Max(0, (rr * rr - d2) / d2)) * (large == sweep ? -1 : 1);
        double cx = k * dy + (a.X + b.X) / 2.0, cy = -k * dx + (a.Y + b.Y) / 2.0;
        double t1 = Math.Atan2(a.Y - cy, a.X - cx), t2 = Math.Atan2(b.Y - cy, b.X - cx), delta = t2 - t1;
        if (sweep && delta < 0) delta += 2 * Math.PI;
        if (!sweep && delta > 0) delta -= 2 * Math.PI;
        path.AddArc((float)(cx - rr), (float)(cy - rr), (float)(2 * rr), (float)(2 * rr), (float)(t1 * 180 / Math.PI), (float)(delta * 180 / Math.PI));
    }
}
