using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;
using System.Windows.Forms;
using Microsoft.Win32;

namespace RetypoSetup;

/// <summary>The same monochrome palette as the Retypo settings window (light/dark follows Windows).</summary>
internal sealed class Th
{
    public readonly bool Dark;
    public readonly Color Back, Sidebar, Card, CardHover, Input, Text, Muted, Disabled, Accent, AccentHover, OnAccent,
        Pill, Ink, InkText, InkMuted, NavSelected, Good, Bad;

    public static readonly string UiFamily = Has("Segoe UI Variable Text") ? "Segoe UI Variable Text" : "Segoe UI";
    public static readonly string UiStrong = Has("Segoe UI Variable Text Semibold") ? "Segoe UI Variable Text Semibold" : "Segoe UI Semibold";
    public static readonly string Display = Has("Segoe UI Variable Display") ? "Segoe UI Variable Display" : "Segoe UI";
    public static readonly string DisplayStrong = Has("Segoe UI Variable Display Semib") ? "Segoe UI Variable Display Semib" : "Segoe UI Semibold";
    public static readonly string IconFamily = Has("Segoe Fluent Icons") ? "Segoe Fluent Icons" : "Segoe MDL2 Assets";

    public static readonly Font Body = new Font(UiFamily, 10f);
    public static readonly Font BodyStrong = new Font(UiStrong, 10f);
    public static readonly Font Caption = new Font(UiFamily, 8.75f);
    public static readonly Font Nav = new Font(UiFamily, 10.5f);
    public static readonly Font Subtitle = new Font(DisplayStrong, 13f);
    public static readonly Font Title = new Font(Display, 20f);
    public static readonly Font Big = new Font(DisplayStrong, 22f);
    public static readonly Font Logo = new Font(DisplayStrong, 17f);
    public static readonly Font Icon = new Font(IconFamily, 12f);
    public static readonly Font IconSmall = new Font(IconFamily, 9f);
    public static readonly Font IconBig = new Font(IconFamily, 22f);

    public const string GCheck = "\uE73E", GShield = "\uEA18", GPerson = "\uE77B", GFolder = "\uE838", GError = "\uE783",
        GDownload = "\uE896", GLock = "\uE72E", GDelete = "\uE74D", GRefresh = "\uE72C", GInfo = "\uE946";

    private static bool Has(string name)
    {
        using (var f = new Font(name, 10f)) return string.Equals(f.Name, name, StringComparison.OrdinalIgnoreCase);
    }

    [DllImport("user32.dll")] private static extern uint GetDpiForSystem();
    private static readonly float Scale = GetScale();
    private static float GetScale() { try { return GetDpiForSystem() / 96f; } catch { return 1f; } }
    public static int S(float px) => (int)Math.Round(px * Scale);

    public static Th Current { get; } = new Th(IsDark());

    private static bool IsDark()
    {
        try
        {
            using (var k = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize"))
                return k?.GetValue("AppsUseLightTheme") is int v && v == 0;
        }
        catch { return false; }
    }

    private Th(bool dark)
    {
        Dark = dark;
        if (dark)
        {
            Back = Color.FromArgb(18, 18, 18); Sidebar = Color.FromArgb(26, 26, 26); Card = Color.FromArgb(30, 30, 30);
            CardHover = Color.FromArgb(37, 37, 37); Input = Color.FromArgb(42, 42, 42); Text = Color.FromArgb(242, 242, 242);
            Muted = Color.FromArgb(150, 150, 150); Disabled = Color.FromArgb(92, 92, 92); Accent = Color.FromArgb(240, 240, 240);
            AccentHover = Color.White; OnAccent = Color.FromArgb(17, 17, 17); Pill = Color.FromArgb(88, 88, 88);
            Ink = Color.FromArgb(236, 236, 236); InkText = Color.FromArgb(17, 17, 17); InkMuted = Color.FromArgb(90, 90, 90);
            NavSelected = Color.FromArgb(38, 38, 38); Good = Color.FromArgb(90, 200, 110); Bad = Color.FromArgb(240, 110, 110);
        }
        else
        {
            Back = Color.FromArgb(233, 232, 234); Sidebar = Color.White; Card = Color.White;
            CardHover = Color.FromArgb(248, 248, 249); Input = Color.FromArgb(242, 242, 243); Text = Color.FromArgb(20, 20, 20);
            Muted = Color.FromArgb(122, 122, 122); Disabled = Color.FromArgb(178, 178, 178); Accent = Color.FromArgb(28, 28, 28);
            AccentHover = Color.FromArgb(55, 55, 55); OnAccent = Color.White; Pill = Color.FromArgb(125, 125, 125);
            Ink = Color.FromArgb(30, 30, 30); InkText = Color.White; InkMuted = Color.FromArgb(190, 190, 190);
            NavSelected = Color.FromArgb(241, 241, 242); Good = Color.FromArgb(40, 160, 70); Bad = Color.FromArgb(205, 60, 60);
        }
    }

    public static GraphicsPath Rounded(RectangleF r, float radius)
    {
        var p = new GraphicsPath();
        float d = Math.Min(radius * 2, Math.Min(r.Width, r.Height));
        if (d <= 0) { p.AddRectangle(r); return p; }
        p.AddArc(r.X, r.Y, d, d, 180, 90);
        p.AddArc(r.Right - d, r.Y, d, d, 270, 90);
        p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
        p.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
        p.CloseFigure();
        return p;
    }

    public static void Fill(Graphics g, RectangleF r, float radius, Color c)
    {
        g.SmoothingMode = SmoothingMode.AntiAlias;
        using (var p = Rounded(r, radius))
        using (var b = new SolidBrush(c)) g.FillPath(b, p);
    }

    /// <summary>The dark "ink" card with soft diagonal bands, as on the dashboard.</summary>
    public void PaintInk(Graphics g, Rectangle r, int radius)
    {
        g.SmoothingMode = SmoothingMode.AntiAlias;
        using (var path = Rounded(r, radius))
        {
            using (var b = new SolidBrush(Ink)) g.FillPath(b, path);
            var clip = g.Clip;
            g.SetClip(path, CombineMode.Intersect);
            using (var b = new SolidBrush(Dark ? Color.FromArgb(18, 0, 0, 0) : Color.FromArgb(14, 255, 255, 255)))
            {
                float w = r.Width;
                g.FillPolygon(b, new[] { new PointF(r.X + w * 0.35f, r.Y), new PointF(r.X + w * 0.75f, r.Y), new PointF(r.X + w * 0.45f, r.Bottom), new PointF(r.X + w * 0.05f, r.Bottom) });
                g.FillPolygon(b, new[] { new PointF(r.X + w * 0.85f, r.Y), new PointF(r.X + w * 1.1f, r.Y), new PointF(r.X + w * 0.8f, r.Bottom), new PointF(r.X + w * 0.55f, r.Bottom) });
            }
            g.Clip = clip;
        }
    }

    [DllImport("dwmapi.dll")] private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int value, int size);
    [DllImport("uxtheme.dll", CharSet = CharSet.Unicode)] private static extern int SetWindowTheme(IntPtr hwnd, string? app, string? id);

    public void ApplyChrome(Form f)
    {
        try
        {
            int dark = Dark ? 1 : 0, round = 2, caption = ColorTranslator.ToWin32(Sidebar);
            DwmSetWindowAttribute(f.Handle, 20, ref dark, 4);
            DwmSetWindowAttribute(f.Handle, 33, ref round, 4);
            DwmSetWindowAttribute(f.Handle, 35, ref caption, 4);
        }
        catch { /* older Windows */ }
    }

    /// <summary>Dark scroll bars for a text box in dark mode.</summary>
    public void ThemeScrollBars(Control c)
    {
        if (!Dark) return;
        c.HandleCreated += (_, _) => { try { SetWindowTheme(c.Handle, "DarkMode_Explorer", null); } catch { } };
    }
}

/// <summary>Base for owner-drawn controls: double-buffered, paints its parent's color behind rounded corners.</summary>
internal abstract class Owner : Control
{
    protected readonly Th T = Th.Current;
    protected bool Hover, Down;

    protected Owner()
    {
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw |
                 ControlStyles.UserPaint | ControlStyles.SupportsTransparentBackColor, true);
        Font = Th.Body;
        BackColor = Color.Transparent;
    }

    protected Color Underlay
    {
        get
        {
            for (var c = Parent; c != null; c = c.Parent) if (c.BackColor.A == 255) return c.BackColor; // skip transparent panels
            return T.Back;
        }
    }
    protected override void OnMouseEnter(EventArgs e) { Hover = true; Invalidate(); base.OnMouseEnter(e); }
    protected override void OnMouseLeave(EventArgs e) { Hover = false; Down = false; Invalidate(); base.OnMouseLeave(e); }
    protected override void OnMouseDown(MouseEventArgs e) { if (e.Button == MouseButtons.Left) { Down = true; Focus(); Invalidate(); } base.OnMouseDown(e); }
    protected override void OnMouseUp(MouseEventArgs e) { Down = false; Invalidate(); base.OnMouseUp(e); }
    protected override void OnEnabledChanged(EventArgs e) { Invalidate(); base.OnEnabledChanged(e); }
    protected override void OnGotFocus(EventArgs e) { Invalidate(); base.OnGotFocus(e); }
    protected override void OnLostFocus(EventArgs e) { Invalidate(); base.OnLostFocus(e); }
    protected override void OnTextChanged(EventArgs e) { Invalidate(); base.OnTextChanged(e); }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        if (e.KeyCode is Keys.Space or Keys.Enter) { OnClick(EventArgs.Empty); e.Handled = true; }
        base.OnKeyDown(e);
    }

    protected void FocusRing(Graphics g, Rectangle r, float radius)
    {
        if (!Focused || !ShowFocusCues) return;
        using (var p = Th.Rounded(new RectangleF(r.X + 1, r.Y + 1, r.Width - 3, r.Height - 3), radius))
        using (var pen = new Pen(T.Text, Th.S(1.5f))) g.DrawPath(pen, p);
    }
}

/// <summary>Pill button: primary (ink), secondary (grey) or segment (selected = grey pill).</summary>
internal sealed class Pill : Owner
{
    public bool Primary { get; set; }
    public bool Segment { get; set; }
    public bool Selected { get; set; }
    public string? Glyph { get; set; }

    public Pill(string text, bool primary = false)
    {
        Text = text;
        Primary = primary;
        Cursor = Cursors.Hand;
        TabStop = true;
        Height = Th.S(38);
        FitWidth();
    }

    public void FitWidth()
    {
        int w = TextRenderer.MeasureText(Text, Th.Body).Width + Th.S(44);
        if (Glyph != null) w += Th.S(24);
        Width = Math.Max(Th.S(96), w);
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.Clear(Underlay);
        var r = new Rectangle(0, 0, Width - 1, Height - 1);
        Color fill, fg;
        if (!Enabled) { fill = T.Input; fg = T.Disabled; }
        else if (Primary) { fill = Hover ? T.AccentHover : T.Accent; fg = T.OnAccent; }
        else if (Segment && Selected) { fill = T.Pill; fg = Color.White; }
        else
        {
            fill = Underlay == T.Card ? T.Input : T.Card;
            if (Hover) fill = Blend(fill, T.Text, 0.06f);
            fg = T.Text;
        }
        if (Down && Enabled) fill = Blend(fill, T.Text, 0.08f);
        Th.Fill(g, r, Height / 2f, fill);
        var textRect = r;
        if (Glyph != null)
        {
            int tw = TextRenderer.MeasureText(Text, Th.Body).Width, total = tw + Th.S(24);
            int x = (Width - total) / 2;
            TextRenderer.DrawText(g, Glyph, Th.IconSmall, new Rectangle(x, 0, Th.S(18), Height), fg, TextFormatFlags.VerticalCenter | TextFormatFlags.HorizontalCenter);
            textRect = new Rectangle(x + Th.S(24), 0, tw + 2, Height);
        }
        TextRenderer.DrawText(g, Text, Th.Body, textRect, fg, TextFormatFlags.VerticalCenter | TextFormatFlags.HorizontalCenter | TextFormatFlags.NoPrefix);
        FocusRing(g, r, Height / 2f);
    }

    public static Color Blend(Color a, Color b, float t) =>
        Color.FromArgb((int)(a.R + (b.R - a.R) * t), (int)(a.G + (b.G - a.G) * t), (int)(a.B + (b.B - a.B) * t));
}

/// <summary>Check box with text, drawn in the app style.</summary>
internal sealed class CheckRow : Owner
{
    private bool _checked;
    public string? Description { get; set; }
    public event EventHandler? CheckedChanged;
    public bool Checked { get => _checked; set { if (_checked == value) return; _checked = value; Invalidate(); CheckedChanged?.Invoke(this, EventArgs.Empty); } }

    public CheckRow(string text, bool on, string? description = null)
    {
        Text = text;
        _checked = on;
        Description = description;
        Cursor = Cursors.Hand;
        TabStop = true;
        Height = Th.S(description == null ? 34 : 52);
    }

    protected override void OnClick(EventArgs e) { if (Enabled) Checked = !Checked; base.OnClick(e); }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.Clear(Underlay);
        int box = Th.S(20), y = Description == null ? (Height - box) / 2 : Th.S(6);
        var r = new Rectangle(0, y, box, box);
        if (_checked && Enabled)
        {
            Th.Fill(g, r, Th.S(6), Hover ? T.AccentHover : T.Accent);
            TextRenderer.DrawText(g, Th.GCheck, Th.IconSmall, r, T.OnAccent, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
        }
        else
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            using (var p = Th.Rounded(new RectangleF(r.X + 0.75f, r.Y + 0.75f, r.Width - 1.5f, r.Height - 1.5f), Th.S(6)))
            using (var pen = new Pen(Enabled ? (Hover ? T.Text : T.Muted) : T.Disabled, Th.S(1.5f))) g.DrawPath(pen, p);
        }
        int tx = box + Th.S(12);
        var fg = Enabled ? T.Text : T.Disabled;
        if (Description == null)
            TextRenderer.DrawText(g, Text, Th.Body, new Rectangle(tx, 0, Width - tx, Height), fg, TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix);
        else
        {
            TextRenderer.DrawText(g, Text, Th.Body, new Point(tx, Th.S(5)), fg, TextFormatFlags.NoPrefix);
            TextRenderer.DrawText(g, Description, Th.Caption, new Rectangle(tx, Th.S(28), Width - tx, Height - Th.S(28)), T.Muted, TextFormatFlags.NoPrefix | TextFormatFlags.WordBreak);
        }
        if (Focused && ShowFocusCues) FocusRing(g, new Rectangle(r.X - 2, r.Y - 2, r.Width + 4, r.Height + 4), Th.S(8));
    }
}

/// <summary>A selectable card with a radio circle, icon, title and description.</summary>
internal sealed class ChoiceCard : Owner
{
    private bool _selected;
    public string Glyph { get; set; }
    public string Description { get; set; }
    public event EventHandler? Selected;
    public bool IsSelected { get => _selected; set { _selected = value; Invalidate(); } }

    public ChoiceCard(string glyph, string title, string description)
    {
        Glyph = glyph;
        Text = title;
        Description = description;
        Cursor = Cursors.Hand;
        TabStop = true;
        Height = Th.S(76);
    }

    protected override void OnClick(EventArgs e) { if (!_selected) { IsSelected = true; Selected?.Invoke(this, EventArgs.Empty); } base.OnClick(e); }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.Clear(Underlay);
        var r = new Rectangle(0, 0, Width - 1, Height - 1);
        Th.Fill(g, r, Th.S(18), Hover && !_selected ? T.CardHover : T.Card);
        if (_selected)
            using (var p = Th.Rounded(new RectangleF(1, 1, Width - 3, Height - 3), Th.S(17)))
            using (var pen = new Pen(T.Accent, Th.S(2))) g.DrawPath(pen, p);

        int c = Th.S(40), cy = (Height - c) / 2;
        var circle = new Rectangle(Th.S(18), cy, c, c);
        using (var b = new SolidBrush(_selected ? T.Accent : T.Input)) g.FillEllipse(b, circle);
        TextRenderer.DrawText(g, Glyph, Th.Icon, circle, _selected ? T.OnAccent : T.Text, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);

        int tx = circle.Right + Th.S(16), right = Width - Th.S(54);
        TextRenderer.DrawText(g, Text, Th.BodyStrong, new Point(tx, Th.S(16)), T.Text, TextFormatFlags.NoPrefix);
        TextRenderer.DrawText(g, Description, Th.Caption, new Rectangle(tx, Th.S(40), right - tx, Height - Th.S(42)), T.Muted,
            TextFormatFlags.NoPrefix | TextFormatFlags.WordBreak | TextFormatFlags.EndEllipsis);

        // radio
        int rr = Th.S(20);
        var radio = new Rectangle(Width - Th.S(38), (Height - rr) / 2, rr, rr);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        using (var pen = new Pen(_selected ? T.Accent : T.Muted, Th.S(1.5f))) g.DrawEllipse(pen, radio);
        if (_selected)
        {
            var dot = Rectangle.Inflate(radio, -Th.S(5), -Th.S(5));
            using (var b = new SolidBrush(T.Accent)) g.FillEllipse(b, dot);
        }
        FocusRing(g, r, Th.S(18));
    }
}

/// <summary>White rounded card that hosts other controls.</summary>
internal class CardBox : Panel
{
    protected readonly Th T = Th.Current;
    public int Radius { get; set; } = Th.S(18);
    public bool Ink { get; set; }

    public CardBox()
    {
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw | ControlStyles.UserPaint, true);
        BackColor = T.Card;
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.Clear(UiColors.Underlay(Parent, T.Back));
        if (Ink) T.PaintInk(g, new Rectangle(0, 0, Width, Height), Radius);
        else Th.Fill(g, new Rectangle(0, 0, Width, Height), Radius, BackColor);
        base.OnPaint(e);
    }
}

/// <summary>Rounded progress bar.</summary>
internal sealed class ProgressPill : Owner
{
    private int _value;
    public int Value { get => _value; set { _value = Math.Max(0, Math.Min(100, value)); Invalidate(); } }
    public ProgressPill() { Height = Th.S(8); TabStop = false; }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.Clear(Underlay);
        Th.Fill(g, new Rectangle(0, 0, Width, Height), Height / 2f, T.Input);
        if (_value > 0)
            Th.Fill(g, new Rectangle(0, 0, Math.Max(Height, Width * _value / 100), Height), Height / 2f, T.Accent);
    }
}

/// <summary>A text box inside a rounded grey field.</summary>
internal sealed class Field : Panel
{
    private readonly Th _t = Th.Current;
    public TextBox Box { get; } = new TextBox { BorderStyle = BorderStyle.None, Font = Th.Body };

    public Field()
    {
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw | ControlStyles.UserPaint, true);
        BackColor = _t.Input;
        Box.BackColor = _t.Input;
        Box.ForeColor = _t.Text;
        Height = Th.S(40);
        Controls.Add(Box);
        Box.GotFocus += (_, _) => Invalidate();
        Box.LostFocus += (_, _) => Invalidate();
    }

    protected override void OnLayout(LayoutEventArgs e)
    {
        base.OnLayout(e);
        Box.SetBounds(Th.S(14), (Height - Box.PreferredHeight) / 2, Width - Th.S(28), Box.PreferredHeight);
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.Clear(UiColors.Underlay(Parent, _t.Card));
        Th.Fill(g, new Rectangle(0, 0, Width - 1, Height - 1), Th.S(12), _t.Input);
        if (Box.Focused)
            using (var p = Th.Rounded(new RectangleF(0.75f, 0.75f, Width - 2.5f, Height - 2.5f), Th.S(12)))
            using (var pen = new Pen(_t.Accent, Th.S(1.5f))) g.DrawPath(pen, p);
    }
}

/// <summary>Steps of the install with their state (waiting, running, done, failed).</summary>
internal sealed class StepList : Owner
{
    public enum State { Waiting, Running, Done, Failed, Skipped }
    private readonly string[] _names;
    private readonly State[] _states;
    private readonly string?[] _notes;

    public StepList(params string[] names)
    {
        _names = names;
        _states = new State[names.Length];
        _notes = new string?[names.Length];
        Height = Th.S(44) * names.Length;
        TabStop = false;
    }

    public void Set(int i, State s, string? note = null)
    {
        if (i < 0 || i >= _names.Length) return;
        _states[i] = s;
        _notes[i] = note;
        Invalidate();
    }

    public void Rename(int i, string name) { _names[i] = name; Invalidate(); }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.Clear(Underlay);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        int row = Th.S(44), c = Th.S(26);
        for (int i = 0; i < _names.Length; i++)
        {
            int y = i * row;
            var circle = new Rectangle(0, y + (row - c) / 2, c, c);
            var st = _states[i];
            Color fill = st switch { State.Done => T.Accent, State.Failed => T.Bad, State.Running => T.Pill, _ => T.Input };
            using (var b = new SolidBrush(fill)) g.FillEllipse(b, circle);
            string glyph = st switch { State.Done => Th.GCheck, State.Failed => "\uE711", State.Skipped => "\uE738", _ => "" };
            if (glyph.Length > 0)
                TextRenderer.DrawText(g, glyph, Th.IconSmall, circle, st == State.Skipped ? T.Muted : (st == State.Done ? T.OnAccent : Color.White),
                    TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
            else if (st == State.Running)
                using (var b = new SolidBrush(Color.White)) g.FillEllipse(b, Rectangle.Inflate(circle, -Th.S(8), -Th.S(8)));
            var color = st is State.Waiting or State.Skipped ? T.Muted : T.Text;
            var font = st == State.Running ? Th.BodyStrong : Th.Body;
            int tx = c + Th.S(14);
            TextRenderer.DrawText(g, _names[i], font, new Point(tx, y + (row - font.Height) / 2), color, TextFormatFlags.NoPrefix);
            if (_notes[i] != null)
            {
                int nx = tx + TextRenderer.MeasureText(_names[i], font).Width + Th.S(6);
                TextRenderer.DrawText(g, _notes[i], Th.Caption, new Rectangle(nx, y, Width - nx, row), st == State.Failed ? T.Bad : T.Muted,
                    TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix | TextFormatFlags.EndEllipsis);
            }
        }
    }
}

/// <summary>A label painted in the theme (WinForms labels flicker and don't do word wrap nicely).</summary>
internal sealed class TextLabel : Owner
{
    public Color? Color { get; set; }
    public bool Wrap { get; set; } = true;
    public TextLabel(string text, Font font, Color? color = null) { Text = text; Font = font; Color = color; TabStop = false; }

    public void FitHeight(int width)
    {
        Width = width;
        Height = TextRenderer.MeasureText(Text, Font, new Size(width, int.MaxValue), TextFormatFlags.WordBreak | TextFormatFlags.NoPrefix).Height + Th.S(2);
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        e.Graphics.Clear(Underlay);
        TextRenderer.DrawText(e.Graphics, Text, Font, ClientRectangle, Color ?? T.Text,
            TextFormatFlags.NoPrefix | (Wrap ? TextFormatFlags.WordBreak : TextFormatFlags.EndEllipsis));
    }
}

internal static class UiColors
{
    public static Color Underlay(Control? parent, Color fallback)
    {
        for (var c = parent; c != null; c = c.Parent) if (c.BackColor.A == 255) return c.BackColor;
        return fallback;
    }
}
