using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;
using System.Windows.Forms;
using Microsoft.Win32;

namespace FixIt;

/// <summary>
/// Windows 11 style palette (like the Settings app and PowerToys): light/dark from the
/// system theme, accent color from the user's Windows accent.
/// </summary>
internal sealed class Theme
{
    public bool Dark { get; }
    public Color Back { get; }        // window background
    public Color Card { get; }        // setting cards
    public Color CardHover { get; }
    public Color CardBorder { get; }
    public Color Input { get; }       // text boxes
    public Color InputBorder { get; }
    public Color Text { get; }
    public Color Muted { get; }
    public Color Disabled { get; }
    public Color Accent { get; }
    public Color AccentHover { get; }
    public Color OnAccent { get; }
    public Color NavSelected { get; }
    public Color NavHover { get; }
    public Color Good { get; }
    public Color Bad { get; }
    public Color Warn { get; }

    // Fonts: Segoe UI Variable is the Windows 11 UI font; GDI falls back to Segoe UI.
    public static readonly string UiFamily = FontExists("Segoe UI Variable Text") ? "Segoe UI Variable Text" : "Segoe UI";
    public static readonly string DisplayFamily = FontExists("Segoe UI Variable Display") ? "Segoe UI Variable Display" : "Segoe UI";
    public static readonly string IconFamily = FontExists("Segoe Fluent Icons") ? "Segoe Fluent Icons" : "Segoe MDL2 Assets";

    public static readonly Font Body = new(UiFamily, 10f);
    public static readonly Font BodyStrong = new(UiFamily, 10f, FontStyle.Bold);
    public static readonly Font Caption = new(UiFamily, 8.75f);
    public static readonly Font Subtitle = new(DisplayFamily, 13f, FontStyle.Bold);
    public static readonly Font PageTitle = new(DisplayFamily, 21f, FontStyle.Bold);
    public static readonly Font Icon16 = new(IconFamily, 12f);
    public static readonly Font Icon12 = new(IconFamily, 9f);
    public static readonly Font Icon24 = new(IconFamily, 18f);

    private static bool FontExists(string name)
    {
        using var f = new Font(name, 10f);
        return string.Equals(f.Name, name, StringComparison.OrdinalIgnoreCase);
    }

    private Theme(bool dark)
    {
        Dark = dark;
        var accent = SystemAccent() ?? Color.FromArgb(0, 120, 212);
        if (dark)
        {
            Back = Color.FromArgb(32, 32, 32);
            Card = Color.FromArgb(43, 43, 43);
            CardHover = Color.FromArgb(50, 50, 50);
            CardBorder = Color.FromArgb(29, 29, 29);
            Input = Color.FromArgb(45, 45, 45);
            InputBorder = Color.FromArgb(70, 70, 70);
            Text = Color.FromArgb(255, 255, 255);
            Muted = Color.FromArgb(200, 200, 200);
            Disabled = Color.FromArgb(120, 120, 120);
            Accent = Lighten(accent, 0.35f); // Windows uses a lighter accent on dark backgrounds
            AccentHover = Lighten(accent, 0.5f);
            OnAccent = Color.Black;
            NavSelected = Color.FromArgb(45, 45, 45);
            NavHover = Color.FromArgb(40, 40, 40);
            Good = Color.FromArgb(108, 203, 95);
            Bad = Color.FromArgb(255, 153, 164);
            Warn = Color.FromArgb(252, 225, 0);
        }
        else
        {
            Back = Color.FromArgb(243, 243, 243);
            Card = Color.FromArgb(251, 251, 251);
            CardHover = Color.FromArgb(246, 246, 246);
            CardBorder = Color.FromArgb(229, 229, 229);
            Input = Color.White;
            InputBorder = Color.FromArgb(213, 213, 213);
            Text = Color.FromArgb(27, 27, 27);
            Muted = Color.FromArgb(96, 96, 96);
            Disabled = Color.FromArgb(160, 160, 160);
            Accent = Darken(accent, 0.1f);
            AccentHover = Darken(accent, 0.2f);
            OnAccent = Color.White;
            NavSelected = Color.FromArgb(234, 234, 234);
            NavHover = Color.FromArgb(237, 237, 237);
            Good = Color.FromArgb(15, 123, 15);
            Bad = Color.FromArgb(196, 43, 28);
            Warn = Color.FromArgb(157, 93, 0);
        }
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
            int caption = Back.R | (Back.G << 8) | (Back.B << 16);
            DwmSetWindowAttribute(f.Handle, 35, ref caption, sizeof(int));     // DWMWA_CAPTION_COLOR
        }
        catch { /* older Windows */ }
    }

    // ------------------------------------------------------------ drawing helpers
    public static GraphicsPath Rounded(RectangleF r, float radius)
    {
        var p = new GraphicsPath();
        float d = radius * 2;
        if (d <= 0) { p.AddRectangle(r); return p; }
        p.AddArc(r.X, r.Y, d, d, 180, 90);
        p.AddArc(r.Right - d, r.Y, d, d, 270, 90);
        p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
        p.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
        p.CloseFigure();
        return p;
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
