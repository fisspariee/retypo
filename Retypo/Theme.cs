using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;
using System.Windows.Forms;
using Microsoft.Win32;

namespace Retypo;

/// <summary>
/// Monochrome dashboard palette: soft grey background, white rounded cards, charcoal ("ink")
/// accents and grey pills. Light/dark follows the Windows setting.
/// </summary>
internal sealed class Theme
{
    public bool Dark { get; }
    public Color Back { get; }        // content background
    public Color Sidebar { get; }
    public Color Card { get; }
    public Color CardHover { get; }
    public Color CardBorder { get; }
    public Color Input { get; }       // fields and secondary buttons inside cards
    public Color InputBorder { get; }
    public Color Text { get; }
    public Color Muted { get; }
    public Color Disabled { get; }
    public Color Accent { get; }      // primary buttons, switches: charcoal in light theme, near-white in dark
    public Color AccentHover { get; }
    public Color OnAccent { get; }
    public Color Pill { get; }        // selected pill / status chip (mid grey)
    public Color Ink { get; }         // featured dark card
    public Color InkText { get; }
    public Color InkMuted { get; }
    public Color NavSelected { get; }
    public Color NavHover { get; }
    public Color Good { get; }
    public Color Bad { get; }
    public Color Warn { get; }
    /// <summary>State color (switch on, today, focus): the Windows accent, or Windows blue when it is grey.</summary>
    public Color On { get; }
    public Color OnText { get; }

    public static readonly string UiFamily = FontExists("Segoe UI Variable Text") ? "Segoe UI Variable Text" : "Segoe UI";
    public static readonly string UiStrongFamily = FontExists("Segoe UI Variable Text Semibold") ? "Segoe UI Variable Text Semibold" : "Segoe UI Semibold";
    public static readonly string DisplayFamily = FontExists("Segoe UI Variable Display") ? "Segoe UI Variable Display" : "Segoe UI";
    public static readonly string DisplayStrongFamily = FontExists("Segoe UI Variable Display Semib") ? "Segoe UI Variable Display Semib" : "Segoe UI Semibold";
    public static readonly string IconFamily = FontExists("Segoe Fluent Icons") ? "Segoe Fluent Icons" : "Segoe MDL2 Assets";

    public static readonly Font Body = new(UiFamily, 10f);
    public static readonly Font BodyStrong = new(UiStrongFamily, 10f);
    public static readonly Font Caption = new(UiFamily, 8.75f);
    public static readonly Font Nav = new(UiFamily, 10.5f);
    public static readonly Font Subtitle = new(DisplayFamily, 13f);
    public static readonly Font SubtitleStrong = new(DisplayStrongFamily, 13f);
    public static readonly Font PageTitle = new(DisplayFamily, 20f);
    public static readonly Font Number = new(DisplayStrongFamily, 19f);
    public static readonly Font Logo = new(DisplayStrongFamily, 17f);
    public static readonly Font Icon16 = new(IconFamily, 12f);
    public static readonly Font Icon12 = new(IconFamily, 9f);
    public static readonly Font Icon24 = new(IconFamily, 18f);

    public static int CardRadius => S(18);
    public static int FieldRadius => S(10);

    private static bool FontExists(string name)
    {
        using var f = new Font(name, 10f);
        return string.Equals(f.Name, name, StringComparison.OrdinalIgnoreCase);
    }

    private Theme(bool dark)
    {
        Dark = dark;
        if (dark)
        {
            Back = Color.FromArgb(18, 18, 18);
            Sidebar = Color.FromArgb(26, 26, 26);
            Card = Color.FromArgb(30, 30, 30);
            CardHover = Color.FromArgb(37, 37, 37);
            CardBorder = Card;
            Input = Color.FromArgb(42, 42, 42);
            InputBorder = Color.FromArgb(52, 52, 52);
            Text = Color.FromArgb(242, 242, 242);
            Muted = Color.FromArgb(150, 150, 150);
            Disabled = Color.FromArgb(92, 92, 92);
            Accent = Color.FromArgb(240, 240, 240);
            AccentHover = Color.White;
            OnAccent = Color.FromArgb(17, 17, 17);
            Pill = Color.FromArgb(88, 88, 88);
            Ink = Color.FromArgb(236, 236, 236);
            InkText = Color.FromArgb(17, 17, 17);
            InkMuted = Color.FromArgb(90, 90, 90);
            NavSelected = Color.FromArgb(38, 38, 38);
            NavHover = Color.FromArgb(33, 33, 33);
            Good = Color.FromArgb(90, 200, 110);
            Bad = Color.FromArgb(240, 110, 110);
            Warn = Color.FromArgb(230, 180, 60);
            var acc = SystemAccent();
            On = acc is Color a ? Lighten(a, 0.35f) : Color.FromArgb(96, 205, 255);
        }
        else
        {
            Back = Color.FromArgb(233, 232, 234);
            Sidebar = Color.White;
            Card = Color.White;
            CardHover = Color.FromArgb(248, 248, 249);
            CardBorder = Card;
            Input = Color.FromArgb(242, 242, 243);
            InputBorder = Color.FromArgb(226, 226, 228);
            Text = Color.FromArgb(20, 20, 20);
            Muted = Color.FromArgb(100, 100, 100); // 4.8:1 on the grey page, 5.9:1 on cards
            Disabled = Color.FromArgb(178, 178, 178);
            Accent = Color.FromArgb(28, 28, 28);
            AccentHover = Color.FromArgb(55, 55, 55);
            OnAccent = Color.White;
            Pill = Color.FromArgb(96, 96, 96);
            Ink = Color.FromArgb(30, 30, 30);
            InkText = Color.White;
            InkMuted = Color.FromArgb(190, 190, 190);
            NavSelected = Color.FromArgb(241, 241, 242);
            NavHover = Color.FromArgb(247, 247, 248);
            Good = Color.FromArgb(22, 128, 52);
            Bad = Color.FromArgb(196, 43, 28);
            Warn = Color.FromArgb(150, 95, 0);
            var acc = SystemAccent();
            On = acc is Color a ? (Luma(a) > 0.45 ? Darken(a, 0.3f) : a) : Color.FromArgb(0, 95, 184);
        }
        OnText = Luma(On) > 0.5 ? Color.FromArgb(17, 17, 17) : Color.White;
    }

    /// <summary>"flat" (default); "glow2", "glow", "bands", "sheen", "sheen2", "glass", "gradient" only for comparison pictures (RETYPO_INK_STYLE).</summary>
    public static string InkStyle = Environment.GetEnvironmentVariable("RETYPO_INK_STYLE") ?? "flat";

    /// <summary>Soft background tint of a status color: chips like "Нет ключа", "Ошибка".</summary>
    public Color TintOf(Color c, Color? on = null) => Blend(on ?? Card, c, Dark ? 0.24f : 0.13f);

    private static double Luma(Color c) => (0.2126 * c.R + 0.7152 * c.G + 0.0722 * c.B) / 255.0;

    /// <summary>Featured "ink" surface with soft, blurred light on it.</summary>
    public void PaintInk(Graphics g, Rectangle r, int radius, bool muted = false)
    {
        g.SmoothingMode = SmoothingMode.AntiAlias;
        var baseColor = muted ? Pill : Ink;
        using var path = Rounded(new RectangleF(r.X, r.Y, r.Width, r.Height), radius);
        using (var b = new SolidBrush(baseColor)) g.FillPath(b, path);
        if (muted || InkStyle == "flat" || r.Width < 2 || r.Height < 2) return;
        var clip = g.Clip;
        g.SetClip(path, CombineMode.Intersect);
        // On the light ink (dark theme) the light is a darker shade; on the dark ink (light theme) a lighter one.
        Color Tone(int a) => Dark ? Color.FromArgb(a, 0, 0, 0) : Color.FromArgb(a, 255, 255, 255);
        // The opposite tone: light on the dark ink, a deeper shade on the light ink... used for the glass top.
        Color Tone2(int a) => Dark ? Color.FromArgb(a, 255, 255, 255) : Color.FromArgb(a, 255, 255, 255);
        Color Light(int a) => Color.FromArgb(a, 255, 255, 255);
        float w = r.Width, h = r.Height;
        switch (InkStyle)
        {
            case "bands":
                using (var b = new SolidBrush(Tone(Dark ? 18 : 14)))
                {
                    g.FillPolygon(b, new[] { new PointF(r.X + w * 0.35f, r.Y), new PointF(r.X + w * 0.75f, r.Y), new PointF(r.X + w * 0.45f, r.Bottom), new PointF(r.X + w * 0.05f, r.Bottom) });
                    g.FillPolygon(b, new[] { new PointF(r.X + w * 0.85f, r.Y), new PointF(r.X + w * 1.1f, r.Y), new PointF(r.X + w * 0.8f, r.Bottom), new PointF(r.X + w * 0.55f, r.Bottom) });
                }
                break;
            case "glow":
                Glow(g, new RectangleF(r.X - w * 0.35f, r.Y - h * 0.6f, w * 1.0f, h * 1.4f), Tone(Dark ? 34 : 30));
                Glow(g, new RectangleF(r.X + w * 0.45f, r.Y + h * 0.35f, w * 0.9f, h * 1.2f), Tone(Dark ? 26 : 22));
                break;
            case "glow2": // stronger glow: clearly visible light spots
                Glow(g, new RectangleF(r.X - w * 0.45f, r.Y - h * 0.7f, w * 1.2f, h * 1.6f), Tone(Dark ? 80 : 70));
                Glow(g, new RectangleF(r.X + w * 0.4f, r.Y + h * 0.3f, w * 1.0f, h * 1.3f), Tone(Dark ? 60 : 55));
                break;
            case "glass": // a soft lighter top like glass, and a glow in the far corner
                using (var lg = new LinearGradientBrush(new RectangleF(r.X, r.Y - 1, w, h * 0.65f + 2), Light(Dark ? 0 : 60), Light(0), 90f))
                {
                    lg.InterpolationColors = new ColorBlend { Colors = new[] { Tone2(Dark ? 70 : 55), Tone2(Dark ? 25 : 20), Tone2(0) }, Positions = new[] { 0f, 0.45f, 1f } };
                    g.FillRectangle(lg, r.X, r.Y, w, h * 0.65f);
                }
                Glow(g, new RectangleF(r.X + w * 0.45f, r.Y + h * 0.35f, w * 0.9f, h * 1.2f), Tone(Dark ? 55 : 45));
                break;
            case "sheen2": // the blurred bands, stronger and wider
                Band(g, r, 0.38f, 0.38f, Tone(Dark ? 70 : 55));
                Band(g, r, 0.85f, 0.28f, Tone(Dark ? 55 : 45));
                break;
            case "gradient":
                using (var lg = new LinearGradientBrush(new RectangleF(r.X - 1, r.Y - 1, w + 2, h + 2), Color.Transparent, Tone(Dark ? 40 : 34), 35f))
                    g.FillRectangle(lg, r);
                Glow(g, new RectangleF(r.X - w * 0.3f, r.Y - h * 0.7f, w * 0.9f, h * 1.3f), Tone(Dark ? 22 : 20));
                break;
            default: // "sheen": the old two bands, blurred
                Band(g, r, 0.40f, 0.30f, Tone(Dark ? 30 : 24));
                Band(g, r, 0.82f, 0.22f, Tone(Dark ? 24 : 20));
                break;
        }
        g.Clip = clip;
    }

    /// <summary>A diagonal band of light across the shape that fades out at both edges (no hard lines).</summary>
    private static void Band(Graphics g, Rectangle r, float at, float width, Color c)
    {
        float w = r.Width, h = r.Height, slant = h * 0.55f; // the band leans to the left going down
        float cx = r.X + w * at, bw = Math.Max(w * width, 8);
        // Across the band, at right angles to its slanted edges.
        float len = (float)Math.Sqrt(h * h + slant * slant), nx = h / len, ny = slant / len, half = bw * nx;
        float my = r.Y + h / 2f;
        using var lg = new LinearGradientBrush(new PointF(cx - nx * half, my - ny * half), new PointF(cx + nx * half, my + ny * half), Color.Transparent, Color.Transparent);
        lg.InterpolationColors = new ColorBlend
        {
            Colors = new[] { Color.FromArgb(0, c), Color.FromArgb(c.A / 2, c), c, Color.FromArgb(c.A / 2, c), Color.FromArgb(0, c) },
            Positions = new[] { 0f, 0.3f, 0.5f, 0.7f, 1f },
        };
        lg.WrapMode = WrapMode.TileFlipX;
        // Only one band: clip the brush's repeats away.
        using var poly = new GraphicsPath();
        poly.AddPolygon(new[] { new PointF(cx - bw + slant * 0.5f, r.Y), new PointF(cx + bw + slant * 0.5f, r.Y), new PointF(cx + bw - slant * 0.5f, r.Bottom), new PointF(cx - bw - slant * 0.5f, r.Bottom) });
        g.FillPath(lg, poly);
    }

    /// <summary>A round spot of light, brightest in the middle and fading to nothing at its edge.</summary>
    private static void Glow(Graphics g, RectangleF area, Color c)
    {
        using var p = new GraphicsPath();
        p.AddEllipse(area);
        using var pg = new PathGradientBrush(p) { CenterColor = c, SurroundColors = new[] { Color.FromArgb(0, c) } };
        pg.Blend = new Blend { Factors = new[] { 0f, 0.5f, 1f }, Positions = new[] { 0f, 0.5f, 1f } };
        g.FillPath(pg, p);
    }

    private static Color Lighten(Color c, float k) =>
        Color.FromArgb((int)(c.R + (255 - c.R) * k), (int)(c.G + (255 - c.G) * k), (int)(c.B + (255 - c.B) * k));

    private static Color Darken(Color c, float k) =>
        Color.FromArgb((int)(c.R * (1 - k)), (int)(c.G * (1 - k)), (int)(c.B * (1 - k)));

    /// <summary>The user's Windows accent color (stored as ABGR in the DWM key).</summary>
    private static Color? SystemAccent()
    {
        try
        {
            using var k = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\DWM");
            if (k?.GetValue("AccentColor") is int abgr)
            {
                var c = Color.FromArgb(abgr & 0xFF, (abgr >> 8) & 0xFF, (abgr >> 16) & 0xFF);
                // Ignore near-grey accents: they make buttons look disabled.
                int max = Math.Max(c.R, Math.Max(c.G, c.B)), min = Math.Min(c.R, Math.Min(c.G, c.B));
                return max - min < 40 ? null : c;
            }
        }
        catch { /* default */ }
        return null;
    }

    /// <summary>Windows "Animation effects" setting (Accessibility). Off: no motion, things just change.</summary>
    public static bool MotionEnabled
    {
        get
        {
            try { int on = 1; return !SystemParametersInfo(0x1042, 0, ref on, 0) || on != 0; } // SPI_GETCLIENTAREAANIMATION
            catch { return true; }
        }
    }

    [DllImport("user32.dll")] private static extern bool SystemParametersInfo(int action, int param, ref int value, int winIni);

    /// <summary>Tests can force a theme for screenshots.</summary>
    public static bool? Force { get; set; }

    public static Theme Current()
    {
        if (Force is bool forced) return new Theme(forced);
        try
        {
            using var k = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize");
            return new Theme(k?.GetValue("AppsUseLightTheme") is int v && v == 0);
        }
        catch
        {
            return new Theme(false);
        }
    }

    // ------------------------------------------------------------ DPI
    [DllImport("user32.dll")] private static extern uint GetDpiForSystem();
    public static readonly float Scale = SafeDpi() / 96f;
    private static uint SafeDpi() { try { return GetDpiForSystem(); } catch { return 96; } }
    public static int S(int px) => (int)Math.Round(px * Scale);

    // ------------------------------------------------------------ window chrome
    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int value, int size);

    /// <summary>Dark title bar, caption color that blends with the window, rounded corners (Windows 11).</summary>
    public void ApplyWindowChrome(Form f)
    {
        try
        {
            int dark = Dark ? 1 : 0;
            DwmSetWindowAttribute(f.Handle, 20, ref dark, sizeof(int));        // DWMWA_USE_IMMERSIVE_DARK_MODE
            int round = 2;
            DwmSetWindowAttribute(f.Handle, 33, ref round, sizeof(int));       // DWMWA_WINDOW_CORNER_PREFERENCE
            int caption = Sidebar.R | (Sidebar.G << 8) | (Sidebar.B << 16);
            DwmSetWindowAttribute(f.Handle, 35, ref caption, sizeof(int));     // DWMWA_CAPTION_COLOR
        }
        catch { /* older Windows */ }
    }

    // ------------------------------------------------------------ drawing helpers
    public static GraphicsPath Rounded(RectangleF r, float radius)
    {
        var p = new GraphicsPath();
        radius = Math.Min(radius, Math.Min(r.Width, r.Height) / 2); // a short bar: arcs larger than the shape made a squashed blob
        float d = radius * 2;
        if (d <= 0) { p.AddRectangle(r); return p; }
        p.AddArc(r.X, r.Y, d, d, 180, 90);
        p.AddArc(r.Right - d, r.Y, d, d, 270, 90);
        p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
        p.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
        p.CloseFigure();
        return p;
    }

    /// <summary>The color actually behind a control: the first opaque parent (a transparent panel has none of its own).</summary>
    public static Color BackOf(Control? parent, Color fallback)
    {
        for (var c = parent; c != null; c = c.Parent)
            if (c.BackColor.A == 255) return c.BackColor;
        return fallback;
    }

    /// <summary>Fills a rectangle without anti-aliasing: with it, the edge pixels are only half covered,
    /// and the control's own back color shows through as a thin square frame around rounded shapes.</summary>
    public static void PaintBack(Graphics g, Color color, Rectangle r)
    {
        var mode = g.SmoothingMode;
        g.SmoothingMode = SmoothingMode.None;
        using (var b = new SolidBrush(color)) g.FillRectangle(b, r);
        g.SmoothingMode = mode;
    }

    public static void FillRounded(Graphics g, Color fill, Color border, Rectangle r, int radius)
    {
        g.SmoothingMode = SmoothingMode.AntiAlias;
        var rf = new RectangleF(r.X + 0.5f, r.Y + 0.5f, r.Width - 1f, r.Height - 1f);
        using var path = Rounded(rf, radius);
        using (var b = new SolidBrush(fill)) g.FillPath(b, path);
        if (border != Color.Empty)
            using (var pen = new Pen(border)) g.DrawPath(pen, path);
    }

    public static Color Blend(Color a, Color b, float t) =>
        Color.FromArgb((int)(a.R + (b.R - a.R) * t), (int)(a.G + (b.G - a.G) * t), (int)(a.B + (b.B - a.B) * t));
}

/// <summary>Segoe Fluent Icons / MDL2 glyphs used in the UI.</summary>
internal static class Glyph
{
    public const string Home = "\uE80F", Settings = "\uE713", Keyboard = "\uE765", Robot = "\uE99A",
        Blocked = "\uE733", Edit = "\uE70F", Info = "\uE946", Globe = "\uE774", Clipboard = "\uE77F",
        Bell = "\uEA8F", Power = "\uE7E8", Clock = "\uE916", Font = "\uE8D2", Text = "\uE8E9", Add = "\uE710",
        Delete = "\uE74D", Up = "\uE70E", Down = "\uE70D", Open = "\uE8A7", Folder = "\uE838", Code = "\uE943",
        Shield = "\uEA18", Lock = "\uE72E", Undo = "\uE7A7", Check = "\uE73E", Error = "\uE783", App = "\uE71D",
        Key = "\uE8D7", Play = "\uE768", Refresh = "\uE72C", View = "\uE890", Hide = "\uED1A", Heart = "\uEB51",
        Cursor = "\uE8B0", ChevronRight = "\uE76C", Sparkle = "\uE945";
}
