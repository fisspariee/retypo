using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Globalization;
using System.Linq;
using System.Windows.Forms;
using static Retypo.Theme;

namespace Retypo;

// Building blocks of the "Обзор" dashboard page.

/// <summary>Horizontal row of cards with relative widths and a fixed height, inside a StackPanel.</summary>
internal sealed class HRow : Panel, IAutoHeight
{
    private readonly List<(Control c, float weight)> _items = new();
    public int RowHeight { get; set; }
    public int Gap { get; set; } = S(14);

    public HRow(Theme t, int height)
    {
        RowHeight = height;
        BackColor = t.Back;
        Margin = new Padding(0, 0, 0, S(10));
    }

    public HRow Add(Control c, float weight = 1)
    {
        _items.Add((c, weight));
        Controls.Add(c);
        return this;
    }

    public int HeightFor(int width) => RowHeight;

    protected override void OnLayout(LayoutEventArgs levent)
    {
        base.OnLayout(levent);
        float total = _items.Sum(i => i.weight);
        int free = Width - Gap * (_items.Count - 1), x = 0;
        for (int i = 0; i < _items.Count; i++)
        {
            int w = i == _items.Count - 1 ? Width - x : (int)(free * _items[i].weight / total);
            _items[i].c.SetBounds(x, 0, w, Height);
            x += w + Gap;
        }
    }
}

/// <summary>Number card: caption, big number, small trend line. The featured one is drawn in "ink".</summary>
internal sealed class StatCard : FluentControl
{
    public string Label { get; set; }
    public string Value { get; set; }
    public string Note { get; set; }
    /// <summary>+1 up (green arrow), -1 down (red), 0 no arrow.</summary>
    public int Trend { get; set; }
    public string TrendText { get; set; } = "";
    public bool Featured { get; set; }

    public StatCard(Theme t, string caption, string value, string note, bool featured = false) : base(t)
    {
        Label = caption;
        Value = value;
        Note = note;
        Featured = featured;
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        Prepare(g);
        PaintBack(g, BackOf(Parent, T.Back), ClientRectangle);
        var r = new Rectangle(0, 0, Width, Height);
        Color text, muted;
        if (Featured) { T.PaintInk(g, r, CardRadius); text = T.InkText; muted = T.InkMuted; }
        else { FillRounded(g, T.Card, Color.Empty, r, CardRadius); text = T.Text; muted = T.Muted; }

        int x = S(20);
        TextRenderer.DrawText(g, Label, Body, new Rectangle(x, S(18), Width - x - S(12), S(22)), Featured ? text : muted,
            TextFormatFlags.EndEllipsis | TextFormatFlags.SingleLine);
        TextRenderer.DrawText(g, Value, Number, new Point(x - S(2), S(42)), text);
        int y = S(84);
        if (Trend != 0)
        {
            // Neutral: fewer fixes than yesterday is not bad news (fewer mistakes, or just less typing).
            var c = muted;
            int lineH = TextRenderer.MeasureText("A", Caption).Height;
            Icons.Draw(g, Trend > 0 ? Glyph.TrendUp : Glyph.TrendDown, new Rectangle(x - S(2), y, S(16), lineH), c, S(16));
            TextRenderer.DrawText(g, TrendText, Caption, new Point(x + S(16), y), c);
            x += S(20) + TextRenderer.MeasureText(TrendText, Caption).Width;
        }
        TextRenderer.DrawText(g, Note, Caption, new Rectangle(x, y, Width - x - S(12), S(20)), muted,
            TextFormatFlags.EndEllipsis | TextFormatFlags.SingleLine);
    }
}

/// <summary>Card with a title, a round action button and custom content painted by the owner.</summary>
internal class DashCard : CardPanel
{
    protected readonly Theme T;
    public string Title { get; }

    public DashCard(Theme t, string title) : base(t)
    {
        T = t;
        Title = title;
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e);
        if (Title.Length > 0)
            TextRenderer.DrawText(e.Graphics, Title, Subtitle, new Point(S(22), S(18)), T.Text);
    }
}

/// <summary>Bar chart of fixes per day: flat rounded bars on faint grid lines; today in the accent color with its value on top.</summary>
internal sealed class BarChart : DashCard
{
    private int[] _values = Array.Empty<int>();
    private string[] _labels = Array.Empty<string>();
    private int _highlight = -1;
    private int _hover = -1;

    public BarChart(Theme t, string title) : base(t, title)
    {
        SetStyle(ControlStyles.ResizeRedraw, true);
    }

    public void SetData(int[] values, string[] labels, int highlight)
    {
        _values = values;
        _labels = labels;
        _highlight = highlight;
        Invalidate();
    }

    private Rectangle Plot => new(S(66), S(70), Width - S(66) - S(26), Height - S(70) - S(46));

    private static int NiceMax(int max)
    {
        if (max <= 4) return 4;
        double step = Math.Pow(10, Math.Floor(Math.Log10(max / 4.0)));
        foreach (var m in new[] { 1, 2, 2.5, 5, 10 })
            if (step * m * 4 >= max) return (int)Math.Ceiling(step * m * 4);
        return max;
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        int h = -1;
        if (_values.Length > 0)
        {
            var p = Plot;
            float slot = p.Width / (float)_values.Length;
            int i = (int)((e.X - p.X) / slot);
            if (e.X >= p.X && i >= 0 && i < _values.Length) h = i;
        }
        if (h != _hover) { _hover = h; Invalidate(); }
    }

    protected override void OnMouseLeave(EventArgs e) { base.OnMouseLeave(e); _hover = -1; Invalidate(); }

    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e);
        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        var p = Plot;
        int max = NiceMax(_values.DefaultIfEmpty(0).Max());
        using (var grid = new Pen(Blend(T.Card, T.Text, T.Dark ? 0.10f : 0.08f), 1))
            for (int i = 0; i <= 4; i++)
            {
                int v = max * i / 4;
                int y = p.Bottom - p.Height * i / 4;
                TextRenderer.DrawText(g, v.ToString(), Caption, new Rectangle(S(18), y - S(10), S(40), S(20)), T.Muted,
                    TextFormatFlags.Right | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);
                g.DrawLine(grid, p.X - S(4), y, p.Right, y);
            }
        if (_values.Length == 0) return;
        float slot = p.Width / (float)_values.Length;
        int barW = (int)Math.Min(S(46), slot * 0.62f);
        bool sparseLabels = _values.Length > 12;
        for (int i = 0; i < _values.Length; i++)
        {
            int x = (int)(p.X + slot * i + (slot - barW) / 2);
            int h = Math.Max(_values[i] > 0 ? S(8) : S(4), (int)(p.Height * (_values[i] / (double)max)));
            var bar = new Rectangle(x, p.Bottom - h, barW, h);
            if (_values[i] == 0)
                FillRounded(g, i == _highlight ? T.TintOf(T.On) : T.Input, Color.Empty, bar, Math.Min(barW / 2, S(2)));
            else
                FillRounded(g, i == _highlight ? T.On : T.Ink, Color.Empty, bar, Math.Min(barW / 3, S(10)));
            if (i == _highlight && i != _hover)
            {
                var v = _values[i].ToString();
                TextRenderer.DrawText(g, v, BodyStrong, new Rectangle(x - S(20), bar.Top - S(26), barW + S(40), S(22)), T.Text,
                    TextFormatFlags.HorizontalCenter | TextFormatFlags.Bottom | TextFormatFlags.NoPadding);
            }
            if (i == _hover)
            {
                var tip = _values[i].ToString();
                var sz = TextRenderer.MeasureText(tip, BodyStrong);
                var tr = new Rectangle(x + barW / 2 - sz.Width / 2 - S(8), bar.Top - S(32), sz.Width + S(16), S(26));
                FillRounded(g, T.Accent, Color.Empty, tr, S(13));
                TextRenderer.DrawText(g, tip, BodyStrong, tr, T.OnAccent, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
            }
            if (!sparseLabels || i % 5 == (_values.Length - 1) % 5)
            {
                bool hl = i == _highlight;
                TextRenderer.DrawText(g, _labels[i], hl ? BodyStrong : Body,
                    new Rectangle((int)(p.X + slot * i) - S(10), p.Bottom + S(12), (int)slot + S(20), S(22)), hl ? T.Text : T.Muted,
                    TextFormatFlags.HorizontalCenter | TextFormatFlags.NoPadding);
            }
        }
    }
}

/// <summary>Ring with a percentage in the middle.</summary>
internal sealed class Donut : FluentControl
{
    public double Value { get; set; }

    public Donut(Theme t) : base(t) { Size = new Size(S(64), S(64)); }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        Prepare(g);
        int pw = S(7);
        var r = new Rectangle(pw / 2 + 1, pw / 2 + 1, Width - pw - 2, Height - pw - 2);
        using (var track = new Pen(T.Input, pw)) g.DrawEllipse(track, r);
        using (var arc = new Pen(T.Ink, pw) { StartCap = LineCap.Round, EndCap = LineCap.Round })
            if (Value > 0) g.DrawArc(arc, r, -90, (float)(360 * Math.Min(1, Value)));
        TextRenderer.DrawText(g, $"{Value * 100:0}%", BodyStrong, ClientRectangle, T.Text,
            TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);
    }
}

/// <summary>Last fixes as a table with status pills. Shows no text, only metadata.</summary>
internal sealed class RecentTable : DashCard
{
    private List<FixRecord> _rows = new();
    public const int RowH = 50;

    public RecentTable(Theme t) : base(t, L.T("Последние исправления")) { }

    public void SetRows(IEnumerable<FixRecord> rows)
    {
        _rows = rows.ToList();
        Height = S(70) + S(40) + Math.Max(1, _rows.Count) * S(RowH) + S(8);
        Invalidate();
    }

    // A property, not a cached field: the language can change while the app runs.
    private static (string title, float x)[] Columns => new[]
    {
        (L.T("Когда"), 0f), (L.T("Программа"), 0.2f), (L.T("Нейросеть"), 0.43f), (L.T("Символов"), 0.66f), (L.T("Время"), 0.77f), (L.T("Статус"), 0.88f),
    };

    private static string When(DateTime t)
    {
        var today = DateTime.Now.Date;
        if (t.Date == today) return L.T("сегодня, ") + t.ToString("HH:mm");
        if (t.Date == today.AddDays(-1)) return L.T("вчера, ") + t.ToString("HH:mm");
        return t.ToString("d MMM, HH:mm", CultureInfo.GetCultureInfo("ru-RU"));
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e);
        var g = e.Graphics;
        int left = S(22), w = Width - S(44), y = S(64);
        using (var pen = new Pen(T.Input, S(1))) g.DrawLine(pen, left, y, left + w, y);
        foreach (var (title, fx) in Columns)
            TextRenderer.DrawText(g, title, Body, new Point(left + (int)(w * fx), y + S(11)), T.Muted);
        y += S(40);
        using (var pen = new Pen(T.Input, S(1))) g.DrawLine(pen, left, y, left + w, y);

        if (_rows.Count == 0)
        {
            TextRenderer.DrawText(g, L.T("Пока пусто. Нажмите горячую клавишу в любом поле с текстом: выделять ничего не нужно."), Body,
                new Rectangle(left, y, w, S(RowH)), T.Muted, TextFormatFlags.VerticalCenter);
            return;
        }
        var flags = TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.SingleLine | TextFormatFlags.NoPadding;
        foreach (var r in _rows)
        {
            Rectangle Cell(int col) => new(left + (int)(w * Columns[col].x), y, (int)(w * ((col + 1 < Columns.Length ? Columns[col + 1].x : 1f) - Columns[col].x)) - S(10), S(RowH));
            TextRenderer.DrawText(g, When(r.Time), Body, Cell(0), T.Text, flags);
            var app = r.App.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) ? r.App[..^4] : r.App;
            if (app.Length > 0) app = char.ToUpperInvariant(app[0]) + app[1..];
            TextRenderer.DrawText(g, app.Length == 0 ? "—" : app, BodyStrong, Cell(1), T.Text, flags);
            var prov = r.Provider == "local" ? L.T("только раскладка") : r.Provider.Length == 0 ? "—" : r.Provider;
            TextRenderer.DrawText(g, prov, Body, Cell(2), T.Text, flags);
            TextRenderer.DrawText(g, r.Chars.ToString(), Body, Cell(3), T.Text, flags);
            TextRenderer.DrawText(g, r.Ms >= 1000 ? L.F("{0:0.0} с", r.Ms / 1000.0) : L.F("{0} мс", r.Ms), Body, Cell(4), T.Text, flags);

            // Only a failure gets a chip: a "Done" chip on every row says nothing.
            switch (r.Result)
            {
                case "fixed":
                    { var cell = Cell(5); Icons.Draw(g, Glyph.Check, new Rectangle(cell.X - S(1), cell.Y, S(16), cell.Height), T.Muted, S(16)); }
                    break;
                case "clean":
                    TextRenderer.DrawText(g, L.T("без ошибок"), Caption, Cell(5), T.Muted, flags);
                    break;
                default:
                    var label = L.T("Ошибка");
                    var sz = TextRenderer.MeasureText(label, Caption);
                    var pill = new Rectangle(Cell(5).X, y + (S(RowH) - S(26)) / 2, sz.Width + S(24), S(26));
                    FillRounded(g, T.TintOf(T.Bad), Color.Empty, pill, S(13));
                    TextRenderer.DrawText(g, label, Caption, pill, T.Bad, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);
                    break;
            }
            y += S(RowH);
        }
    }
}

/// <summary>Draws key caps like  [Ctrl] + [Alt] + [F].</summary>
internal static class KeyCaps
{
    /// <summary>
    /// Draws the shortcut as key caps within <paramref name="maxWidth"/>: big caps if they fit, smaller ones if not,
    /// and plain text with "…" as the last resort (a long shortcut in a narrow window).
    /// </summary>
    public static int Draw(Graphics g, Theme t, string hotkey, int x, int y, int h, int maxWidth)
    {
        var pretty = Hotkey.Pretty(hotkey);
        var parts = pretty.Split('+');
        foreach (var big in new[] { true, false })
        {
            int kh = big ? h : h - S(8);
            if (TotalWidth(parts, big, kh) <= maxWidth) return Caps(g, t, parts, x, y + (h - kh) / 2, kh, big);
        }
        TextRenderer.DrawText(g, pretty, BodyStrong, new Rectangle(x, y, maxWidth, h), t.Text,
            TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.SingleLine);
        return x + maxWidth;
    }

    private static int KeyWidth(string part, bool big, int h) =>
        Math.Max(h, TextRenderer.MeasureText(part, big ? SubtitleStrong : BodyStrong).Width + S(big ? 24 : 16));

    private static int TotalWidth(string[] parts, bool big, int h) => parts.Sum(p => KeyWidth(p, big, h)) + (parts.Length - 1) * S(22);

    private static int Caps(Graphics g, Theme t, string[] parts, int x, int y, int h, bool big)
    {
        var font = big ? SubtitleStrong : BodyStrong;
        for (int i = 0; i < parts.Length; i++)
        {
            int w = KeyWidth(parts[i], big, h);
            var key = new Rectangle(x, y, w, h);
            // the key's lower edge gives it some depth
            FillRounded(g, Blend(t.Input, t.Text, 0.12f), Color.Empty, new Rectangle(x, y + S(3), w, h), S(10));
            FillRounded(g, t.Input, Color.Empty, key, S(10));
            TextRenderer.DrawText(g, parts[i], font, key, t.Text, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);
            x += w;
            if (i < parts.Length - 1)
            {
                TextRenderer.DrawText(g, "+", Body, new Rectangle(x, y, S(22), h), t.Muted, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
                x += S(22);
            }
        }
        return x;
    }
}
