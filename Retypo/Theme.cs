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
            Muted = Color.FromArgb(122, 122, 122);
            Disabled = Color.FromArgb(178, 178, 178);
            Accent = Color.FromArgb(28, 28, 28);
            AccentHover = Color.FromArgb(55, 55, 55);
            OnAccent = Color.White;
            Pill = Color.FromArgb(125, 125, 125);
            Ink = Color.FromArgb(30, 30, 30);
            InkText = Color.White;
            InkMuted = Color.FromArgb(190, 190, 190);
            NavSelected = Color.FromArgb(241, 241, 242);
            NavHover = Color.FromArgb(247, 247, 248);
            Good = Color.FromArgb(40, 160, 70);
            Bad = Color.FromArgb(205, 60, 60);
            Warn = Color.FromArgb(185, 125, 0);
        }
    }

    /// <summary>Featured "ink" surface with soft diagonal bands, as in the reference dashboard.</summary>
    public void PaintInk(Graphics g, Rectangle r, int radius, bool muted = false)
    {
        g.SmoothingMode = SmoothingMode.AntiAlias;
        var baseColor = muted ? Pill : Ink;
        using var path = Rounded(new RectangleF(r.X, r.Y, r.Width, r.Height), radius);
        using (var b = new SolidBrush(baseColor)) g.FillPath(b, path);
        if (muted) return;
        var clip = g.Clip;
        g.SetClip(path, CombineMode.Intersect);
        var band = Dark ? Color.FromArgb(18, 0, 0, 0) : Color.FromArgb(14, 255, 255, 255);
        using (var b = new SolidBrush(band))
        {
            float h = r.Height, w = r.Width;
            g.FillPolygon(b, new[] { new PointF(r.X + w * 0.35f, r.Y), new PointF(r.X + w * 0.75f, r.Y), new PointF(r.X + w * 0.45f, r.Bottom), new PointF(r.X + w * 0.05f, r.Bottom) });
            g.FillPolygon(b, new[] { new PointF(r.X + w * 0.85f, r.Y), new PointF(r.X + w * 1.1f, r.Y), new PointF(r.X + w * 0.8f, r.Bottom), new PointF(r.X + w * 0.55f, r.Bottom) });
        }
        g.Clip = clip;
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
