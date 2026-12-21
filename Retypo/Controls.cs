using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Text;
using System.Windows.Forms;
using Microsoft.Win32;
using static Retypo.Theme;

namespace Retypo;

// Windows 11 style controls drawn by hand (WinForms' own look is from Windows 7).

/// <summary>Base for owner-drawn controls: double-buffered, transparent to the parent's background.</summary>
internal abstract class FluentControl : Control
{
    protected Theme T { get; }
    protected bool Hover { get; private set; }
    protected bool Pressed { get; private set; }

    protected FluentControl(Theme t)
    {
        T = t;
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw |
                 ControlStyles.UserPaint | ControlStyles.SupportsTransparentBackColor, true);
        BackColor = Color.Transparent;
        Font = Body;
    }

    protected override void OnMouseEnter(EventArgs e) { Hover = true; Invalidate(); base.OnMouseEnter(e); }
    protected override void OnMouseLeave(EventArgs e) { Hover = false; Pressed = false; Invalidate(); base.OnMouseLeave(e); }
    protected override void OnMouseDown(MouseEventArgs e) { if (e.Button == MouseButtons.Left) { Pressed = true; Invalidate(); } base.OnMouseDown(e); }
    protected override void OnMouseUp(MouseEventArgs e) { Pressed = false; Invalidate(); base.OnMouseUp(e); }
    protected override void OnEnabledChanged(EventArgs e) { Invalidate(); base.OnEnabledChanged(e); }

    protected static void Prepare(Graphics g)
    {
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.TextRenderingHint = TextRenderingHint.ClearTypeGridFit;
        g.PixelOffsetMode = PixelOffsetMode.HighQuality;
    }
}

/// <summary>On/Off switch like in Windows 11 Settings: the knob slides over in 150 ms (instantly with animations off).</summary>
internal sealed class ToggleSwitch : FluentControl
{
    private bool _checked;
    private float _pos;          // 0 = off, 1 = on; between the two while the knob slides
    private float _from;
    private long _start;
    private readonly Timer _timer = new() { Interval = 15 };
    private const double SlideMs = 150;
    public event EventHandler? CheckedChanged;

    public ToggleSwitch(Theme t, bool value) : base(t)
    {
        _checked = value;
        _pos = value ? 1 : 0;
        Size = new Size(S(46), S(24));
        Cursor = Cursors.Hand;
        TabStop = true;
        _timer.Tick += (_, _) => Step();
    }

    public bool Checked
    {
        get => _checked;
        set { if (_checked == value) return; _checked = value; Slide(); CheckedChanged?.Invoke(this, EventArgs.Empty); }
    }

    private void Slide()
    {
        if (!IsHandleCreated || !Visible || !MotionEnabled) { _timer.Stop(); _pos = _checked ? 1 : 0; Invalidate(); return; }
        _from = _pos; // a click mid-slide turns the knob around from where it is
        _start = System.Diagnostics.Stopwatch.GetTimestamp();
        _timer.Start();
    }

    private void Step()
    {
        double t = System.Diagnostics.Stopwatch.GetElapsedTime(_start).TotalMilliseconds / SlideMs;
        if (t >= 1) { t = 1; _timer.Stop(); }
        float eased = 1 - (float)Math.Pow(1 - t, 3); // ease-out: moves at once, settles softly
        _pos = _from + ((_checked ? 1 : 0) - _from) * eased;
        Invalidate();
    }

    protected override void Dispose(bool disposing) { if (disposing) _timer.Dispose(); base.Dispose(disposing); }

    protected override void OnClick(EventArgs e) { Focus(); Checked = !Checked; base.OnClick(e); }
    protected override void OnKeyDown(KeyEventArgs e) { if (e.KeyCode == Keys.Space) Checked = !Checked; base.OnKeyDown(e); }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        Prepare(g);
        int w = S(44), h = S(24);
        var track = new Rectangle(Width - w - 1, (Height - h) / 2, w, h);
        float p = _pos;
        var under = BackOf(Parent, T.Card);
        Color offFill = Hover ? T.CardHover : under, offLine = Enabled ? T.Muted : T.Disabled;
        Color onFill = !Enabled ? T.Input : Hover ? Blend(T.On, T.Text, 0.12f) : T.On;
        FillRounded(g, Blend(offFill, onFill, p), Blend(offLine, onFill, p), track, h / 2);
        float dOff = Pressed || Hover ? S(16) : S(14), d = dOff + (S(18) - dOff) * p;
        float cx = track.Left + h / 2f + (w - h) * p;
        var knobColor = Blend(offLine, Enabled ? T.OnText : T.Disabled, p);
        using (var b = new SolidBrush(knobColor)) g.FillEllipse(b, cx - d / 2, track.Top + (h - d) / 2f, d, d);
        if (Focused && ShowFocusCues)
            using (var pen = new Pen(T.Text, 1.5f)) using (var fp = Rounded(new RectangleF(track.X - 2.5f, track.Y - 2.5f, w + 5, h + 5), h / 2 + 3)) g.DrawPath(pen, fp);
    }
}

/// <summary>Rounded button: accent ("primary") or subtle, with optional icon glyph.</summary>
internal sealed class FluentButton : FluentControl
{
    public bool Primary { get; set; }
    public string? Icon { get; set; }
    /// <summary>Segmented pill (Day/Week/Month style): white, grey when Selected.</summary>
    public bool Segment { get; set; }
    public bool Selected { get; set; }
    /// <summary>Color behind the rounded corners when the parent paints its own background (e.g. an ink card).</summary>
    public Color? Underlay { get; set; }

    public FluentButton(Theme t, string text, bool primary = false, string? icon = null) : base(t)
    {
        Text = text;
        Primary = primary;
        Icon = icon;
        Cursor = Cursors.Hand;
        TabStop = true;
        Height = S(34);
        Width = PreferredWidth();
    }

    public int PreferredWidth()
    {
        if (Text.Length == 0) return Height; // round icon button
        int w = TextRenderer.MeasureText(Text, Body).Width;
        if (Icon != null) w += S(24);
        return Math.Max(S(32), w + S(32));
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        if (e.KeyCode is Keys.Space or Keys.Enter) OnClick(EventArgs.Empty);
        base.OnKeyDown(e);
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        Prepare(g);
        var r = new Rectangle(0, 0, Width, Height);
        Color fill, border, fg;
        if (Underlay != Color.Transparent) // transparent: WinForms already painted the parent under us
            PaintBack(g, Underlay ?? BackOf(Parent, T.Card), r);
        if (!Enabled) { fill = T.Input; border = Color.Empty; fg = T.Disabled; }
        else if (Segment)
        {
            var idle = BackOf(Parent, T.Card) == T.Back ? T.Card : T.Input;
            fill = Selected ? T.Pill : Hover ? Blend(idle, T.Text, 0.05f) : idle;
            border = Color.Empty; fg = Selected ? Color.White : T.Text;
        }
        else if (Primary)
        {
            fill = Pressed ? Blend(T.Accent, T.Back, 0.25f) : Hover ? T.AccentHover : T.Accent;
            border = Color.Empty; fg = T.OnAccent;
        }
        else
        {
            var baseFill = BackOf(Parent, T.Card) == T.Back ? T.Card : T.Input;
            fill = Pressed ? Blend(baseFill, T.Text, 0.1f) : Hover ? Blend(baseFill, T.Text, 0.05f) : baseFill;
            border = Color.Empty; fg = T.Text;
        }
        FillRounded(g, fill, border, r, Height / 2);
        if (Focused && ShowFocusCues)
            using (var pen = new Pen(T.Text, 1.5f)) using (var p = Rounded(new RectangleF(1.5f, 1.5f, Width - 3, Height - 3), Height / 2 - 1)) g.DrawPath(pen, p);

        var flags = TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding | TextFormatFlags.SingleLine;
        if (Icon != null && Text.Length > 0)
        {
            int tw = TextRenderer.MeasureText(Text, Body).Width;
            int total = S(16) + S(8) + tw;
            int x = (Width - total) / 2;
            TextRenderer.DrawText(g, Icon, Icon12, new Rectangle(x, 0, S(16), Height), fg, flags | TextFormatFlags.HorizontalCenter);
            TextRenderer.DrawText(g, Text, Body, new Rectangle(x + S(24), 0, tw + 2, Height), fg, flags);
        }
        else
        {
            TextRenderer.DrawText(g, Icon ?? Text, Icon != null ? Icon12 : Body, r, fg, flags | TextFormatFlags.HorizontalCenter);
        }
    }
}

/// <summary>Rounded frame around a native TextBox / ComboBox, with the Windows 11 accent underline on focus.</summary>
internal sealed class Framed : Panel
{
    private readonly Theme _t;
    public Control Inner { get; }

    private readonly Color _fill;

    public Framed(Theme t, Control inner, int width, int height = 0, Color? fill = null)
    {
        _t = t;
        Inner = inner;
        _fill = fill ?? t.Input;
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw | ControlStyles.UserPaint, true);
        BackColor = _fill;
        Padding = new Padding(S(12), S(8), S(10), S(6));
        inner.BackColor = _fill;
        inner.ForeColor = t.Text;
        inner.Font = Body;
        if (inner is TextBoxBase tb) tb.BorderStyle = BorderStyle.None;
        inner.Dock = DockStyle.Fill;
        Controls.Add(inner);
        Margin = new Padding(0);
        Width = width;
        Height = height > 0 ? height : S(36);
        inner.GotFocus += (_, _) => Invalidate();
        inner.LostFocus += (_, _) => Invalidate();
        Cursor = Cursors.IBeam;
        Click += (_, _) => inner.Focus();
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        PaintBack(g, BackOf(Parent, _t.Card), ClientRectangle);
        bool focus = Inner.ContainsFocus;
        FillRounded(g, _fill, focus ? _t.On : _fill == _t.Input ? _t.InputBorder : _fill, new Rectangle(0, 0, Width, Height), _fill == _t.Input ? FieldRadius : S(16));
    }
}

/// <summary>Vertical stack: children take the full width, one under another; scrolls when needed.</summary>
internal sealed class StackPanel : Panel
{
    public int Gap { get; set; } = S(4);
    public int MaxContentWidth { get; set; } = S(1000);

    public StackPanel()
    {
        AutoScroll = true;
        SetStyle(ControlStyles.OptimizedDoubleBuffer | ControlStyles.AllPaintingInWmPaint, true);
    }

    /// <summary>Dark scroll bar to match the dark theme.</summary>
    public bool DarkScrollBar { get; set; }

    [System.Runtime.InteropServices.DllImport("uxtheme.dll", CharSet = System.Runtime.InteropServices.CharSet.Unicode)]
    private static extern int SetWindowTheme(IntPtr hwnd, string? app, string? idList);

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        if (DarkScrollBar) try { SetWindowTheme(Handle, "DarkMode_Explorer", null); } catch { /* older Windows */ }
    }

    protected override void OnLayout(LayoutEventArgs levent)
    {
        int width = ClientSize.Width - Padding.Horizontal;
        width = Math.Min(width, MaxContentWidth);
        int y = Padding.Top + AutoScrollPosition.Y;
        foreach (Control c in Controls)
        {
            if (!c.Visible) continue;
            if (c is CardPanel { AttachToPrevious: true }) y -= Gap;
            int h = c is IAutoHeight ah ? ah.HeightFor(width - c.Margin.Horizontal) : c.Height;
            c.SetBounds(Padding.Left + c.Margin.Left, y + c.Margin.Top, width - c.Margin.Horizontal, h);
            y += c.Margin.Vertical + h + Gap;
        }
        AutoScrollMinSize = new Size(0, y - AutoScrollPosition.Y + Padding.Bottom);
        base.OnLayout(levent); // shows or hides the scroll bar; without it the page never scrolled
    }
}

internal interface IAutoHeight { int HeightFor(int width); }

/// <summary>Text block that wraps to the stack's width.</summary>
internal sealed class TextBlock : FluentControl, IAutoHeight
{
    public Color? Color { get; set; }

    public TextBlock(Theme t, string text, Font font, Color? color = null) : base(t)
    {
        Text = text;
        Font = font;
        Color = color;
    }

    public int HeightFor(int width) =>
        TextRenderer.MeasureText(Text, Font, new Size(width, int.MaxValue), TextFormatFlags.WordBreak | TextFormatFlags.NoPadding).Height + S(2);

    protected override void OnPaint(PaintEventArgs e)
    {
        e.Graphics.TextRenderingHint = TextRenderingHint.ClearTypeGridFit;
        TextRenderer.DrawText(e.Graphics, Text, Font, ClientRectangle, Color ?? T.Text,
            TextFormatFlags.WordBreak | TextFormatFlags.NoPadding | TextFormatFlags.Left);
    }

    protected override void OnTextChanged(EventArgs e) { base.OnTextChanged(e); Parent?.PerformLayout(); Invalidate(); }
}

/// <summary>
/// A Windows 11 setting row: icon, title and description on the left, a control on the right.
/// </summary>
internal sealed class SettingCard : Panel, IAutoHeight
{
    private readonly Theme _t;
    private readonly string? _icon;
    private string _title;
    private string? _description;
    private readonly Control? _right;
    public bool Clickable { get; set; }
    private bool _hover;
    public int Radius { get; set; } = CardRadius;
    public bool JoinTop { get; set; }    // stacked cards in one group share an edge
    public bool JoinBottom { get; set; }
    public int MinHeight { get; set; } = S(74);

    public SettingCard(Theme t, string? icon, string title, string? description, Control? right)
    {
        _t = t;
        _icon = icon;
        _title = title;
        _description = description;
        _right = right;
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw | ControlStyles.UserPaint, true);
        BackColor = t.Card;
        Margin = new Padding(0);
        if (right != null) Controls.Add(right);
    }

    public string Title { get => _title; set { _title = value; Invalidate(); } }
    public string? Description { get => _description; set { _description = value; Parent?.PerformLayout(); Invalidate(); } }

    private int TextLeft => _icon != null ? S(70) : S(22);
    private int TextWidth(int width) => Math.Max(S(120), width - TextLeft - (_right?.Width ?? 0) - S(40));

    public int HeightFor(int width)
    {
        int h = TextRenderer.MeasureText(_title, Body, new Size(TextWidth(width), int.MaxValue), TextFormatFlags.WordBreak | TextFormatFlags.NoPadding).Height;
        if (!string.IsNullOrEmpty(_description))
            h += S(2) + TextRenderer.MeasureText(_description, Caption, new Size(TextWidth(width), int.MaxValue), TextFormatFlags.WordBreak | TextFormatFlags.NoPadding).Height;
        return Math.Max(MinHeight, h + S(34));
    }

    protected override void OnLayout(LayoutEventArgs levent)
    {
        base.OnLayout(levent);
        if (_right != null) _right.Location = new Point(Width - _right.Width - S(22), (Height - _right.Height) / 2);
    }

    protected override void OnMouseEnter(EventArgs e) { _hover = true; Invalidate(); base.OnMouseEnter(e); }
    protected override void OnMouseLeave(EventArgs e) { _hover = false; Invalidate(); base.OnMouseLeave(e); }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        PaintBack(g, BackOf(Parent, _t.Back), ClientRectangle);
        var fill = Clickable && _hover ? _t.CardHover : _t.Card;
        // Joined cards: extend the rounded rect past the shared edge so only outer corners are round.
        int top = JoinTop ? -Radius : 0, extra = (JoinTop ? Radius : 0) + (JoinBottom ? Radius : 0);
        FillRounded(g, fill, _t.CardBorder, new Rectangle(0, top, Width, Height + extra), Radius);
        if (JoinTop) using (var pen = new Pen(_t.Dark ? _t.Back : _t.CardBorder)) g.DrawLine(pen, 0, 0, Width, 0);

        if (_icon != null)
        {
            var circle = new Rectangle(S(20), (Height - S(36)) / 2, S(36), S(36));
            g.SmoothingMode = SmoothingMode.AntiAlias;
            using (var b = new SolidBrush(_t.Input)) g.FillEllipse(b, circle);
            TextRenderer.DrawText(g, _icon, Icon12, circle, _t.Text,
                TextFormatFlags.VerticalCenter | TextFormatFlags.HorizontalCenter | TextFormatFlags.NoPadding);
        }

        int tw = TextWidth(Width);
        var titleSize = TextRenderer.MeasureText(_title, Body, new Size(tw, int.MaxValue), TextFormatFlags.WordBreak | TextFormatFlags.NoPadding);
        int descH = string.IsNullOrEmpty(_description) ? 0
            : TextRenderer.MeasureText(_description, Caption, new Size(tw, int.MaxValue), TextFormatFlags.WordBreak | TextFormatFlags.NoPadding).Height + S(2);
        int y = (Height - titleSize.Height - descH) / 2;
        TextRenderer.DrawText(g, _title, Body, new Rectangle(TextLeft, y, tw, titleSize.Height), _t.Text, TextFormatFlags.WordBreak | TextFormatFlags.NoPadding);
        if (descH > 0)
            TextRenderer.DrawText(g, _description, Caption, new Rectangle(TextLeft, y + titleSize.Height + S(2), tw, descH), _t.Muted, TextFormatFlags.WordBreak | TextFormatFlags.NoPadding);

        if (Clickable)
            TextRenderer.DrawText(g, Glyph.ChevronRight, Icon12, new Rectangle(Width - S(40), 0, S(24), Height), _t.Muted,
                TextFormatFlags.VerticalCenter | TextFormatFlags.HorizontalCenter);
    }
}

/// <summary>A rounded card that hosts arbitrary content laid out by the caller.</summary>
internal class CardPanel : Panel
{
    private readonly Theme _t;
    private Color? _fill;
    /// <summary>Card color. It is also the BackColor, so rounded children (buttons, fields) paint their corners in it.</summary>
    public Color? Fill { get => _fill; set { _fill = value; BackColor = value ?? _t.Card; Invalidate(); } }
    public Color? Border { get; set; }

    public CardPanel(Theme t)
    {
        _t = t;
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw | ControlStyles.UserPaint, true);
        BackColor = t.Card;
        Margin = new Padding(0);
        Padding = new Padding(S(22), S(18), S(22), S(18));
    }

    public int Radius { get; set; } = CardRadius;

    /// <summary>Glued under the control above it (expander content), no gap and square top corners.</summary>
    public bool AttachToPrevious { get; set; }

    protected override void OnPaint(PaintEventArgs e)
    {
        PaintBack(e.Graphics, BackOf(Parent, _t.Back), ClientRectangle);
        int r = Radius, top = AttachToPrevious ? -r : 0;
        FillRounded(e.Graphics, Fill ?? _t.Card, Border ?? _t.CardBorder, new Rectangle(0, top, Width, Height - top), r);
        if (AttachToPrevious)
            using (var pen = new Pen(_t.CardBorder)) e.Graphics.DrawLine(pen, 0, 0, Width, 0);
        base.OnPaint(e);
    }
}

/// <summary>Sidebar item: icon + text, rounded highlight and accent pill when selected (Windows 11 Settings).</summary>
internal sealed class NavItem : FluentControl
{
    public string Icon { get; }
    private bool _selected;

    public NavItem(Theme t, string icon, string text) : base(t)
    {
        Icon = icon;
        Text = text;
        Height = S(42);
        Cursor = Cursors.Hand;
    }

    public bool Selected { get => _selected; set { _selected = value; Invalidate(); } }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        Prepare(g);
        PaintBack(g, BackOf(Parent, T.Back), ClientRectangle);
        if (_selected || Hover)
            FillRounded(g, _selected ? T.NavSelected : T.NavHover, Color.Empty, new Rectangle(0, S(1), Width, Height - S(2)), S(12));
        var color = _selected ? T.Text : T.Muted;
        var flags = TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding | TextFormatFlags.SingleLine;
        TextRenderer.DrawText(g, Icon, Icon16, new Rectangle(S(14), 0, S(20), Height), color, flags | TextFormatFlags.HorizontalCenter);
        TextRenderer.DrawText(g, Text, Nav, new Rectangle(S(46), 0, Width - S(50), Height), color, flags);
    }
}

/// <summary>Small colored badge like "Ключ есть".</summary>
internal sealed class Badge : FluentControl
{
    public Color Tint { get; set; }

    public Badge(Theme t, string text, Color tint) : base(t)
    {
        Text = text;
        Tint = tint;
        Font = Caption;
        Height = S(22);
        Width = TextRenderer.MeasureText(text, Caption).Width + S(18);
    }

    protected override void OnTextChanged(EventArgs e)
    {
        base.OnTextChanged(e);
        Width = TextRenderer.MeasureText(Text, Caption).Width + S(18);
        Invalidate();
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        Prepare(g);
        PaintBack(g, BackOf(Parent, T.Card), ClientRectangle);
        var fill = Blend(BackOf(Parent, T.Card), Tint, T.Dark ? 0.22f : 0.12f);
        FillRounded(g, fill, Color.Empty, new Rectangle(0, 0, Width, Height), Height / 2);
        TextRenderer.DrawText(g, Text, Caption, ClientRectangle, Tint,
            TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);
    }
}

/// <summary>Text box that records a key combination when you press it.</summary>
internal sealed class HotkeyBox : TextBox
{
    private string _value = "";

    public HotkeyBox()
    {
        ReadOnly = true;
        Cursor = Cursors.Hand;
        ShortcutsEnabled = false;
        TextAlign = HorizontalAlignment.Center;
    }

    public string Value
    {
        get => _value;
        set { _value = value; Text = Hotkey.Pretty(value); }
    }

    public event EventHandler? ValueChanged;

    protected override void OnEnter(EventArgs e)
    {
        base.OnEnter(e);
        Text = L.T("Нажмите сочетание…");
    }

    protected override void OnLeave(EventArgs e)
    {
        base.OnLeave(e);
        Text = Hotkey.Pretty(_value);
    }

    protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
    {
        // Catch every key (including Alt+... and F10) before the form uses it; plain Tab still moves focus.
        if (!Focused) return base.ProcessCmdKey(ref msg, keyData);
        if ((keyData & Keys.KeyCode) == Keys.Tab && (keyData & (Keys.Control | Keys.Alt)) == 0)
            return base.ProcessCmdKey(ref msg, keyData);
        Record(keyData);
        return true;
    }

    private void Record(Keys keyData)
    {
        var key = keyData & Keys.KeyCode;
        bool win = (Native.GetAsyncKeyState(Native.VK_LWIN) & 0x8000) != 0 || (Native.GetAsyncKeyState(Native.VK_RWIN) & 0x8000) != 0;
        var mods = new List<string>();
        if ((keyData & Keys.Control) != 0) mods.Add("ctrl");
        if ((keyData & Keys.Alt) != 0) mods.Add("alt");
        if ((keyData & Keys.Shift) != 0) mods.Add("shift");
        if (win) mods.Add("win");

        if (key is Keys.ControlKey or Keys.ShiftKey or Keys.Menu or Keys.LWin or Keys.RWin or Keys.None)
        {
            Text = mods.Count > 0 ? Hotkey.Pretty(string.Join("+", mods)) + "+…" : L.T("Нажмите сочетание…");
            return;
        }
        var name = KeyName(key);
        bool isF = key is >= Keys.F1 and <= Keys.F24;
        if (name == null || (mods.Count == 0 && !isF) || (mods.Count == 1 && mods[0] == "shift" && !isF))
        {
            Text = L.T("Нужен Ctrl, Alt или Win + клавиша");
            return;
        }
        mods.Add(name);
        Value = string.Join("+", mods);
        ValueChanged?.Invoke(this, EventArgs.Empty);
        FindForm()?.SelectNextControl(this, true, true, true, true);
    }

    private static string? KeyName(Keys k)
    {
        if (k is >= Keys.A and <= Keys.Z) return ((char)('a' + (k - Keys.A))).ToString();
        if (k is >= Keys.D0 and <= Keys.D9) return ((char)('0' + (k - Keys.D0))).ToString();
        if (k is >= Keys.F1 and <= Keys.F24) return "f" + (k - Keys.F1 + 1);
        return k switch
        {
            Keys.Space => "space", Keys.Insert => "insert", Keys.Delete => "delete", Keys.Home => "home",
            Keys.End => "end", Keys.PageUp => "pageup", Keys.PageDown => "pagedown", Keys.Pause => "pause",
            Keys.Scroll => "scrolllock", Keys.Oemtilde => "`", Keys.OemMinus => "-", Keys.Oemplus => "=",
            Keys.OemOpenBrackets => "[", Keys.Oem6 => "]", Keys.Oem5 => "\\", Keys.Oem1 => ";", Keys.Oem7 => "'",
            Keys.Oemcomma => ",", Keys.OemPeriod => ".", Keys.OemQuestion => "/",
            _ => null,
        };
    }
}

/// <summary>
/// Windows 11 style combo box: rounded field with a chevron; the list opens as a themed menu
/// (the native ComboBox stays white in dark mode). Editable mode has a text box inside.
/// </summary>
internal sealed class ComboField : Panel
{
    private readonly Theme _t;
    private readonly TextBox? _box;
    private int _selected = -1;
    private bool _hover;
    public List<string> Items { get; } = new();
    public event EventHandler? SelectedIndexChanged;
    /// <summary>Raised before the list opens; fill Items lazily here.</summary>
    public event EventHandler? DropDownOpening;
    public event EventHandler? ValueChanged;

    public ComboField(Theme t, bool editable, int width)
    {
        _t = t;
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw | ControlStyles.UserPaint, true);
        BackColor = t.Input;
        Size = new Size(width, S(36));
        Margin = new Padding(0);
        Cursor = editable ? Cursors.Default : Cursors.Hand;
        TabStop = !editable;
        if (editable)
        {
            _box = new TextBox { BorderStyle = BorderStyle.None, BackColor = t.Input, ForeColor = t.Text, Font = Body };
            _box.TextChanged += (_, _) => ValueChanged?.Invoke(this, EventArgs.Empty);
            _box.GotFocus += (_, _) => Invalidate();
            _box.LostFocus += (_, _) => Invalidate();
            _box.KeyDown += (_, e) => { if (e.KeyCode == Keys.Down && e.Alt) ShowDropDown(); };
            Controls.Add(_box);
        }
    }

    public TextBox? Box => _box;

    protected override void OnLayout(LayoutEventArgs levent)
    {
        base.OnLayout(levent);
        if (_box != null) _box.SetBounds(S(12), (Height - _box.PreferredHeight) / 2 + 1, Width - S(12) - S(36), _box.PreferredHeight);
    }

    public int SelectedIndex
    {
        get => _selected;
        set
        {
            _selected = value;
            if (_box != null && value >= 0 && value < Items.Count) _box.Text = Items[value];
            Invalidate();
            SelectedIndexChanged?.Invoke(this, EventArgs.Empty);
        }
    }

    [System.Diagnostics.CodeAnalysis.AllowNull]
    public override string Text
    {
        get => _box?.Text ?? (_selected >= 0 && _selected < Items.Count ? Items[_selected] : "");
        set { if (_box != null) _box.Text = value ?? ""; Invalidate(); }
    }

    protected override void OnMouseEnter(EventArgs e) { _hover = true; Invalidate(); base.OnMouseEnter(e); }
    protected override void OnMouseLeave(EventArgs e) { _hover = false; Invalidate(); base.OnMouseLeave(e); }

    protected override void OnMouseDown(MouseEventArgs e)
    {
        base.OnMouseDown(e);
        if (e.Button != MouseButtons.Left) return;
        if (_box == null || e.X > Width - S(40)) ShowDropDown();
        else _box.Focus();
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (e.KeyCode is Keys.Space or Keys.Enter or Keys.F4 || (e.KeyCode == Keys.Down && e.Alt)) ShowDropDown();
    }

    public void ShowDropDown()
    {
        DropDownOpening?.Invoke(this, EventArgs.Empty);
        if (Items.Count == 0) return;
        var menu = new ContextMenuStrip
        {
            Renderer = new FluentMenuRenderer(_t), Font = Body, ShowImageMargin = false, ShowCheckMargin = true,
            MaximumSize = new Size(Math.Max(Width, S(500)), S(420)), Padding = new Padding(0, S(4), 0, S(4)),
        };
        for (int i = 0; i < Items.Count; i++)
        {
            int index = i;
            var item = new ToolStripMenuItem(Items[i])
            {
                Checked = _box != null ? string.Equals(Items[i], _box.Text, StringComparison.Ordinal) : i == _selected,
                Padding = new Padding(0, S(3), 0, S(3)),
            };
            item.Click += (_, _) => SelectedIndex = index;
            menu.Items.Add(item);
        }
        menu.MinimumSize = new Size(Width, 0);
        menu.Closed += (_, _) => BeginInvoke(new Action(menu.Dispose));
        menu.Show(this, new Point(0, Height + S(2)));
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        PaintBack(g, BackOf(Parent, _t.Card), ClientRectangle);
        var fill = _hover && _box == null ? Blend(_t.Input, _t.Text, 0.04f) : _t.Input;
        bool focus = ContainsFocus && _box != null;
        FillRounded(g, fill, focus ? _t.On : _t.InputBorder, new Rectangle(0, 0, Width, Height), FieldRadius);
        if (_box == null)
            TextRenderer.DrawText(g, Text, Body, new Rectangle(S(13), 0, Width - S(48), Height), _t.Text,
                TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding | TextFormatFlags.EndEllipsis | TextFormatFlags.SingleLine);
        TextRenderer.DrawText(g, Glyph.Down, Icon12, new Rectangle(Width - S(36), 0, S(28), Height), _t.Muted,
            TextFormatFlags.VerticalCenter | TextFormatFlags.HorizontalCenter);
        if (Focused && _box == null && ShowFocusCues)
            using (var pen = new Pen(_t.Text, 1.5f)) using (var p = Rounded(new RectangleF(1.5f, 1.5f, Width - 3, Height - 3), FieldRadius)) g.DrawPath(pen, p);
    }

    protected override void OnGotFocus(EventArgs e) { base.OnGotFocus(e); Invalidate(); }
    protected override void OnLostFocus(EventArgs e) { base.OnLostFocus(e); Invalidate(); }
}

/// <summary>Context menu colors for the tray menu (Windows 11 style, light/dark).</summary>
internal sealed class FluentMenuRenderer : ToolStripProfessionalRenderer
{
    private readonly Theme _t;

    public FluentMenuRenderer(Theme t) : base(new Colors(t)) { _t = t; RoundedEdges = true; }

    protected override void OnRenderMenuItemBackground(ToolStripItemRenderEventArgs e)
    {
        var r = new Rectangle(S(4), 1, e.Item.Width - S(8), e.Item.Height - 2);
        if (e.Item.Selected && e.Item.Enabled)
            FillRounded(e.Graphics, _t.Dark ? Color.FromArgb(61, 61, 61) : Color.FromArgb(234, 234, 234), Color.Empty, r, S(4));
    }

    protected override void OnRenderItemText(ToolStripItemTextRenderEventArgs e)
    {
        e.TextColor = e.Item.Enabled ? _t.Text : _t.Disabled;
        base.OnRenderItemText(e);
    }

    protected override void OnRenderItemCheck(ToolStripItemImageRenderEventArgs e)
    {
        var r = e.ImageRectangle;
        TextRenderer.DrawText(e.Graphics, Glyph.Check, Icon12, r, _t.Text, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
    }

    protected override void OnRenderSeparator(ToolStripSeparatorRenderEventArgs e)
    {
        int y = e.Item.Height / 2;
        using var pen = new Pen(_t.Dark ? Color.FromArgb(64, 64, 64) : Color.FromArgb(225, 225, 225));
        e.Graphics.DrawLine(pen, S(4), y, e.Item.Width - S(4), y);
    }

    private sealed class Colors : ProfessionalColorTable
    {
        private readonly Theme _t;
        public Colors(Theme t) { _t = t; UseSystemColors = false; }
        private Color Menu => _t.Dark ? Color.FromArgb(44, 44, 44) : Color.FromArgb(249, 249, 249);
        public override Color ToolStripDropDownBackground => Menu;
        public override Color ImageMarginGradientBegin => Menu;
        public override Color ImageMarginGradientMiddle => Menu;
        public override Color ImageMarginGradientEnd => Menu;
        public override Color MenuBorder => _t.Dark ? Color.FromArgb(28, 28, 28) : Color.FromArgb(214, 214, 214);
        public override Color MenuItemBorder => Color.Transparent;
        public override Color MenuItemSelected => _t.Dark ? Color.FromArgb(61, 61, 61) : Color.FromArgb(234, 234, 234);
    }
}

/// <summary>"Start with Windows" through the HKCU Run key.</summary>
internal static class Startup
{
    private const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";

    public static bool IsEnabled
    {
        get
        {
            using var k = Registry.CurrentUser.OpenSubKey(RunKey);
            return k?.GetValue("Retypo") is string s && s.Contains(Environment.ProcessPath ?? "\0", StringComparison.OrdinalIgnoreCase);
        }
    }

    public static void Set(bool on)
    {
        using var k = Registry.CurrentUser.CreateSubKey(RunKey);
        k.DeleteValue("FixIt", false); // entry of the app's old name
        if (on) k.SetValue("Retypo", $"\"{Environment.ProcessPath}\"");
        else k.DeleteValue("Retypo", false);
    }
}

/// <summary>
/// Removable words or program names as rounded chips that wrap into rows, glued under the card above
/// (one chip per item instead of one full-width card per item, so a long list stays short).
/// The × removes an item; with the keyboard, arrows pick a chip and Delete removes it.
/// </summary>
internal sealed class ChipList : CardPanel, IAutoHeight
{
    private readonly Theme _t;
    private readonly string _removeTip;
    private readonly ToolTip _tip = new() { InitialDelay = 400 };
    private List<string> _items = new();
    private readonly List<(Rectangle chip, Rectangle x, bool cut)> _boxes = new();
    private int _hover = -1, _focus = -1;
    private bool _hoverX;
    private string? _tipText;
    public event Action<string>? Removed;

    private const TextFormatFlags OneLine = TextFormatFlags.SingleLine | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix | TextFormatFlags.VerticalCenter;
    private static int ChipH => S(30);
    private static int XW => S(28);
    private static int PadL => S(12);
    private static int Gap => S(8);
    private static int Left0 => S(70);   // lines up with the card title above
    private static int Right0 => S(22);
    private static int Top0 => S(2);
    private static int Bottom0 => S(16);

    public ChipList(Theme t, string removeTip) : base(t)
    {
        _t = t;
        _removeTip = removeTip;
        AttachToPrevious = true;
        TabStop = true;
        SetStyle(ControlStyles.Selectable, true);
    }

    /// <summary>Items in natural order: "nick2" before "nick10", like Explorer.</summary>
    public void SetItems(IEnumerable<string> items)
    {
        _items = new List<string>(items);
        _items.Sort(Native.CompareNatural);
        _hover = -1;
        if (_focus >= _items.Count) _focus = _items.Count - 1;
        Visible = _items.Count > 0;
        Parent?.PerformLayout();
        Invalidate();
    }

    /// <summary>Places the chips for a given width; returns the height they need.</summary>
    private int Arrange(int width, List<(Rectangle, Rectangle, bool)>? into)
    {
        into?.Clear();
        int maxW = Math.Max(S(80), width - Left0 - Right0);
        int x = Left0, y = Top0;
        foreach (var s in _items)
        {
            int full = PadL + TextRenderer.MeasureText(s, Body, Size.Empty, TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix).Width + S(4) + XW;
            int w = Math.Min(maxW, full);
            if (x > Left0 && x + w > Left0 + maxW) { x = Left0; y += ChipH + Gap; }
            var chip = new Rectangle(x, y, w, ChipH);
            into?.Add((chip, new Rectangle(chip.Right - XW, y, XW, ChipH), full > w));
            x += w + Gap;
        }
        return y + ChipH + Bottom0;
    }

    public int HeightFor(int width) => _items.Count == 0 ? 0 : Arrange(width, null);

    protected override void OnLayout(LayoutEventArgs levent) { base.OnLayout(levent); Arrange(Width, _boxes); }

    private (int index, bool onX) HitTest(Point p)
    {
        for (int i = 0; i < _boxes.Count; i++)
            if (_boxes[i].chip.Contains(p)) return (i, _boxes[i].x.Contains(p));
        return (-1, false);
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        var (i, onX) = HitTest(e.Location);
        if (i != _hover || onX != _hoverX) { _hover = i; _hoverX = onX; Invalidate(); }
        Cursor = onX ? Cursors.Hand : Cursors.Default;
        // Tip: what × does, or the whole name when the chip had to cut it.
        string? tip = i < 0 ? null : onX ? _removeTip : _boxes[i].cut ? _items[i] : null;
        if (tip != _tipText) { _tipText = tip; _tip.SetToolTip(this, tip); }
    }

    protected override void OnMouseLeave(EventArgs e)
    {
        base.OnMouseLeave(e);
        _hover = -1; _hoverX = false; _tipText = null; _tip.SetToolTip(this, null);
        Invalidate();
    }

    protected override void OnMouseClick(MouseEventArgs e)
    {
        base.OnMouseClick(e);
        if (e.Button != MouseButtons.Left) return;
        var (i, onX) = HitTest(e.Location);
        if (i >= 0 && onX) Remove(i);
    }

    private void Remove(int i)
    {
        var item = _items[i];
        _hover = -1;
        Removed?.Invoke(item); // the owner updates the config and calls SetItems
    }

    protected override bool IsInputKey(Keys keyData) =>
        keyData is Keys.Left or Keys.Right or Keys.Home or Keys.End || base.IsInputKey(keyData);

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (_items.Count == 0) return;
        int f = Math.Max(0, _focus);
        switch (e.KeyCode)
        {
            case Keys.Left: _focus = Math.Max(0, f - 1); break;
            case Keys.Right: _focus = Math.Min(_items.Count - 1, _focus < 0 ? 0 : f + 1); break;
            case Keys.Home: _focus = 0; break;
            case Keys.End: _focus = _items.Count - 1; break;
            case Keys.Delete or Keys.Back: if (_focus >= 0) Remove(_focus); e.Handled = true; return;
            default: return;
        }
        e.Handled = true;
        Invalidate();
    }

    protected override void OnGotFocus(EventArgs e) { base.OnGotFocus(e); if (_focus < 0 && _items.Count > 0) _focus = 0; Invalidate(); }
    protected override void OnLostFocus(EventArgs e) { base.OnLostFocus(e); Invalidate(); }

    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e);
        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        for (int i = 0; i < _boxes.Count && i < _items.Count; i++)
        {
            var (chip, x, _) = _boxes[i];
            bool hover = i == _hover;
            FillRounded(g, hover ? Blend(_t.Input, _t.Text, 0.06f) : _t.Input, Color.Empty, chip, ChipH / 2);
            if (Focused && i == _focus)
                using (var pen = new Pen(_t.Text, Math.Max(1, S(2))))
                using (var path = Rounded(new RectangleF(chip.X - S(2), chip.Y - S(2), chip.Width + S(4), chip.Height + S(4)), ChipH / 2 + S(2)))
                    g.DrawPath(pen, path);
            var text = new Rectangle(chip.X + PadL, chip.Y, chip.Width - PadL - XW, chip.Height);
            TextRenderer.DrawText(g, _items[i], Body, text, _t.Text, OneLine | TextFormatFlags.NoPadding);
            if (hover && _hoverX)
            {
                var c = new Rectangle(x.X + (x.Width - S(20)) / 2 - S(2), x.Y + (x.Height - S(20)) / 2, S(20), S(20));
                using var b = new SolidBrush(Blend(_t.Input, _t.Text, 0.16f));
                g.FillEllipse(b, c);
            }
            TextRenderer.DrawText(g, "\uE711", Icon12, new Rectangle(x.X - S(4), x.Y, x.Width, x.Height), hover && _hoverX ? _t.Text : _t.Muted,
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding); // × (Cancel)
        }
    }

    protected override void Dispose(bool disposing) { if (disposing) _tip.Dispose(); base.Dispose(disposing); }
}
