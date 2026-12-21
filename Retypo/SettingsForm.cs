using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Linq;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading.Tasks;
using System.Windows.Forms;
using static Retypo.Theme;

namespace Retypo;

/// <summary>
/// Settings window in the style of Windows 11 Settings / PowerToys: sidebar, setting cards
/// with toggles, changes apply and save immediately.
/// </summary>
internal sealed class SettingsForm : Form
{
    private readonly AppConfig _cfg;
    private readonly Action<AppConfig>? _apply;
    private readonly Func<bool>? _getEnabled;
    private readonly Action<bool>? _setEnabled;
    private readonly Action? _quit;
    private readonly Stats _stats;
    private readonly Updater? _updater;
    private readonly Action? _installUpdate;
    private readonly Theme _t = Theme.Current();
    private readonly Panel _content = new() { Dock = DockStyle.Fill };
    private readonly List<(NavItem nav, Control page, string title)> _pages = new();

    public const int PageOverview = 0, PageGeneral = 1, PageAi = 2, PageExcluded = 3, PageTry = 4, PageAbout = 5;
    private readonly Timer _saveTimer = new() { Interval = 500 };
    private bool _loading = true;

    /// <summary>Show without taking focus (used for screenshots in tests).</summary>
    public bool NoActivate { get; set; }
    protected override bool ShowWithoutActivation => NoActivate;

    public SettingsForm(AppConfig current, Action<AppConfig>? apply = null, Func<bool>? getEnabled = null,
                        Action<bool>? setEnabled = null, int startPage = 0, Stats? stats = null, Action? quit = null,
                        Updater? updater = null, Action? installUpdate = null)
    {
        _updater = updater;
        _installUpdate = installUpdate;
        _cfg = Clone(current);
        _apply = apply;
        _getEnabled = getEnabled;
        _setEnabled = setEnabled;
        _quit = quit;
        _stats = stats ?? Stats.Load();

        Text = L.T("Retypo — настройки");
        Font = Body;
        AutoScaleMode = AutoScaleMode.None;
        StartPosition = FormStartPosition.CenterScreen;
        ClientSize = new Size(S(1200), S(790));
        MinimumSize = new Size(S(1000), S(620));
        BackColor = _t.Back;
        ForeColor = _t.Text;
        try { Icon = Icon.ExtractAssociatedIcon(Environment.ProcessPath!); } catch { /* no icon */ }

        Controls.Add(_content);
        _content.Controls.Add(BuildHeader());
        Controls.Add(BuildSidebar());

        AddPage(Glyph.Home, L.T("Обзор"), BuildOverview());
        AddPage(Glyph.Settings, L.T("Основное"), BuildGeneral());
        AddPage(Glyph.Robot, L.T("Нейросети"), BuildProviders());
        AddPage(Glyph.Blocked, L.T("Исключения"), BuildExcluded());
        AddPage(Glyph.Edit, L.T("Проверка"), BuildTry());
        AddPage(Glyph.Info, L.T("О программе"), BuildAbout());

        ShowPage(startPage);
        _saveTimer.Tick += (_, _) => { _saveTimer.Stop(); SaveNow(); };
        HandleCreated += (_, _) => _t.ApplyWindowChrome(this);
        FormClosing += (_, _) => { if (_saveTimer.Enabled) { _saveTimer.Stop(); SaveNow(); } };
        _loading = false;
    }

    /// <summary>The config as last saved (TrayApp re-reads it on close).</summary>
    public AppConfig Config => _cfg;
    public bool SavedAny { get; private set; }

    private void Changed()
    {
        if (_loading) return;
        _saveTimer.Stop();
        _saveTimer.Start();
    }

    /// <summary>For screenshots: never write config.json.</summary>
    public bool DisableSave { get; set; }

    private static AppConfig Clone(AppConfig c) =>
        JsonSerializer.Deserialize<AppConfig>(JsonSerializer.Serialize(c, AppConfig.Json), AppConfig.Json)!;

    private void SaveNow()
    {
        if (DisableSave) return;
        try
        {
            if (LiveIgnoreSource != null)
            {
                // Words undone while the window was open join the list; words deleted here stay deleted.
                var running = LiveIgnoreSource();
                _liveSeen ??= new HashSet<string>(_cfg.LiveIgnoreWords);
                foreach (var w in running)
                    if (!_liveSeen.Contains(w) && !_cfg.LiveIgnoreWords.Contains(w)) _cfg.LiveIgnoreWords.Add(w);
                _liveSeen = new HashSet<string>(running);
            }
            _cfg.Save();
            SavedAny = true;
            _apply?.Invoke(Clone(_cfg));
        }
        catch (Exception e)
        {
            MessageBox.Show(this, L.T("Не удалось сохранить настройки: ") + e.Message, "Retypo", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
    }

    // ================================================================ chrome
    private Panel _navList = null!;

    private Control BuildSidebar()
    {
        var side = new Panel { Dock = DockStyle.Left, Width = S(250), BackColor = _t.Sidebar, Padding = new Padding(S(16), S(18), S(16), S(16)) };

        var head = new Panel { Dock = DockStyle.Top, Height = S(74), BackColor = _t.Sidebar };
        head.Paint += (_, e) =>
        {
            var g = e.Graphics;
            AppIcon.Draw(g, new Rectangle(S(6), S(6), S(34), S(34)), true);
            TextRenderer.DrawText(g, "Retypo", Logo, new Point(S(48), S(5)), _t.Text);
        };

        _navList = new Panel { Dock = DockStyle.Fill, BackColor = _t.Sidebar };

        // Bottom: service links (config.json lives on the About page: it is for people who edit files by hand).
        var bottom = new Panel { Dock = DockStyle.Bottom, Height = S(10) + S(44) * (_quit != null ? 2 : 1) + S(12), BackColor = _t.Sidebar };

        int y = S(10);
        void Link(string icon, string text, Action action)
        {
            var item = new NavItem(_t, icon, text) { Bounds = new Rectangle(0, y, S(218), S(42)) };
            item.Click += (_, _) => action();
            bottom.Controls.Add(item);
            y += S(44);
        }
        Link("\uE897", L.T("Справка"), () => OpenUrl("https://github.com/fisspariee/retypo#readme"));
        if (_quit != null) Link("\uE7E8", L.T("Выйти из Retypo"), () => { Close(); _quit(); });

        side.Controls.Add(_navList);
        side.Controls.Add(bottom);
        side.Controls.Add(head);
        return side;
    }

    // ================================================================ header
    private Panel _header = null!;
    private StatusPill _statusPill = null!;

    private Control BuildHeader()
    {
        _header = new Panel { Dock = DockStyle.Top, Height = S(88), BackColor = _t.Back };
        _header.Paint += (_, e) =>
        {
            var title = _pages.Count > 0 ? _pages.First(p => p.page.Visible).title : "";
            TextRenderer.DrawText(e.Graphics, title, PageTitle, new Point(S(30), S(28)), _t.Text);
        };
        _statusPill = new StatusPill(_t, _getEnabled?.Invoke() ?? true, Hotkey.Pretty(_cfg.HotkeyFix));
        _statusPill.Toggled += on => { _setEnabled?.Invoke(on); _overviewRefresh?.Invoke(); };
        _header.Controls.Add(_statusPill);
        void Place() => _statusPill.Location = new Point(_header.Width - _statusPill.Width - S(36), S(26));
        _header.Resize += (_, _) => Place();
        _statusPill.SizeChanged += (_, _) => Place();
        return _header;
    }

    private void AddPage(string icon, string title, Control page)
    {
        var item = new NavItem(_t, icon, title) { Width = S(218), Location = new Point(0, _pages.Count * S(46)) };
        int index = _pages.Count;
        item.Click += (_, _) => ShowPage(index);
        _navList.Controls.Add(item);
        page.Dock = DockStyle.Fill;
        page.Visible = false;
        _content.Controls.Add(page);
        page.BringToFront(); // fill the space under the header
        _pages.Add((item, page, title));
    }

    public int PageCount => _pages.Count;
    /// <summary>Opens the window again on a page (after the interface language changed).</summary>
    public Action<int>? Reopen { get; set; }
    /// <summary>The running app's list of words not to switch (it grows while typing).</summary>
    public Func<List<string>>? LiveIgnoreSource
    {
        get => _liveSource;
        set { _liveSource = value; _liveSeen = value == null ? null : new HashSet<string>(value()); }
    }
    private Func<List<string>>? _liveSource;
    private HashSet<string>? _liveSeen;

    /// <summary>The tray menu turned the typing fix off for a program while this window is open.</summary>
    public void AddLiveExcludedApp(string exe)
    {
        if (_cfg.LiveExcludedApps.Contains(exe, StringComparer.OrdinalIgnoreCase)) return;
        _cfg.LiveExcludedApps.Add(exe);
        if (_exPage != null) RebuildLiveLists();
        SaveNow();
    }
    private int _currentPage;

    public void ShowPage(int index)
    {
        if (index < 0 || index >= _pages.Count) index = 0;
        _currentPage = index;
        for (int i = 0; i < _pages.Count; i++)
        {
            _pages[i].page.Visible = i == index;
            _pages[i].nav.Selected = i == index;
        }
        _header?.Invalidate();
    }

    // ================================================================ building blocks
    private StackPanel Page(string title)
    {
        return new StackPanel { BackColor = _t.Back, Padding = new Padding(S(30), S(2), S(36), S(28)), Gap = S(8), MaxContentWidth = S(1100), DarkScrollBar = _t.Dark };
    }

    private TextBlock Header(string text) => new(_t, text, SubtitleStrong) { Margin = new Padding(S(4), S(18), 0, S(4)) };

    private TextBlock Note(string text) => new(_t, text, Caption, _t.Muted) { Margin = new Padding(S(2), S(2), 0, S(6)) };

    private SettingCard Card(string? icon, string title, string? desc, Control? right) =>
        new(_t, icon, title, desc, right);

    private ToggleSwitch Toggle(bool value, Action<bool> set)
    {
        var t = new ToggleSwitch(_t, value);
        t.CheckedChanged += (_, _) => { set(t.Checked); Changed(); };
        return t;
    }

    /// <summary>Cards of one group: separate rounded cards with a small gap, as in Windows 11 Settings.</summary>
    private static void Join(params SettingCard[] cards)
    {
        foreach (var c in cards) c.Margin = new Padding(0);
    }

    private static void OpenUrl(string url)
    {
        try { Process.Start(new ProcessStartInfo(url) { UseShellExecute = true }); } catch { /* ignore */ }
    }

    private Control Row(params Control[] items)
    {
        var f = new FlowLayoutPanel { AutoSize = true, WrapContents = false, BackColor = Color.Transparent, Margin = new Padding(0) };
        foreach (var c in items) { c.Margin = new Padding(0, 0, S(8), 0); f.Controls.Add(c); }
        f.Size = f.PreferredSize;
        return f;
    }

    // ================================================================ General
    private Control BuildGeneral()
    {
        var p = Page(L.T("Основное"));

        p.Controls.Add(Header(L.T("Горячие клавиши")));
        var fix = new HotkeyBox { Value = _cfg.HotkeyFix };
        var undo = new HotkeyBox { Value = _cfg.HotkeyUndo };
        var fixCard = Card(Glyph.Keyboard, L.T("Исправить текст"), L.T("Исправляет выделенный текст, а если ничего не выделено — весь текст в поле"), new Framed(_t, fix, S(200)));
        var undoCard = Card(Glyph.Undo, L.T("Вернуть как было"), L.T("Отменяет последнее исправление, в том числе смену раскладки при наборе"), new Framed(_t, undo, S(200)));
        void HotkeyChanged(HotkeyBox box, bool isFix)
        {
            var other = isFix ? _cfg.HotkeyUndo : _cfg.HotkeyFix;
            if (string.Equals(box.Value, other, StringComparison.OrdinalIgnoreCase))
            {
                box.Value = isFix ? _cfg.HotkeyFix : _cfg.HotkeyUndo;
                (isFix ? fixCard : undoCard).Description = L.T("Это сочетание уже занято другой командой Retypo");
                return;
            }
            if (isFix) _cfg.HotkeyFix = box.Value; else _cfg.HotkeyUndo = box.Value;
            _statusPill.Hotkey = Hotkey.Pretty(_cfg.HotkeyFix);
            _overviewRefresh?.Invoke();
            Changed();
        }
        fix.ValueChanged += (_, _) => HotkeyChanged(fix, true);
        undo.ValueChanged += (_, _) => HotkeyChanged(undo, false);
        Join(fixCard, undoCard);
        p.Controls.Add(fixCard);
        p.Controls.Add(undoCard);

        p.Controls.Add(Header(L.T("Что исправлять")));
        var live = Card(Glyph.Keyboard, L.T("Исправлять раскладку при наборе"), L.T("Как Punto Switcher: слово, набранное не в той раскладке, меняется после пробела, и раскладка переключается. Не то слово — сразу нажмите «Вернуть как было»"),
            Toggle(_cfg.LiveLayoutFix, v => _cfg.LiveLayoutFix = v));
        var layout = Card(Glyph.Globe, L.T("Неправильная раскладка по горячей клавише"), L.T("ghbdtn → привет, руддщ → hello. Работает без интернета"),
            Toggle(_cfg.LocalLayoutFix, v => _cfg.LocalLayoutFix = v));
        var ai = Card(Glyph.Sparkle, L.T("Опечатки и пунктуация"), L.T("Запятые, точки, опечатки — через нейросеть"),
            Toggle(_cfg.UseAi, v => _cfg.UseAi = v));

        var casing = new ComboField(_t, false, S(220));
        var casingModes = new[] { (Casing.Auto, L.T("По правилам")), (Casing.Keep, L.T("Как написано")), (Casing.Lower, L.T("Всё строчными")) };
        foreach (var (_, label) in casingModes) casing.Items.Add(label);
        casing.SelectedIndex = Math.Max(0, Array.FindIndex(casingModes, m => m.Item1 == Casing.Normalize(_cfg.Capitalization)));
        casing.SelectedIndexChanged += (_, _) => { _cfg.Capitalization = casingModes[casing.SelectedIndex].Item1; Changed(); };
        var caps = Card(Glyph.Font, L.T("Заглавные буквы"), L.T("По правилам — «Привет, как дела?». Как написано — регистр не трогается. Или всё строчными"),
            casing);

        var langs = Row(LangChip(L.T("Русский"), "ru"), LangChip(L.T("Українська"), "uk"), LangChip("English", "en"));
        var lang = Card(Glyph.Text, L.T("Языки"), L.T("Какие языки распознавать и исправлять"), langs);
        Join(live, layout, ai, caps, lang);
        foreach (var c in new[] { live, layout, ai, caps, lang }) p.Controls.Add(c);

        p.Controls.Add(Header(L.T("Поведение")));
        var nothing = new ComboField(_t, false, S(220));
        var nothingModes = new[] { (NothingSelected.All, L.T("Весь текст в поле")), (NothingSelected.Line, L.T("Строку до курсора")), (NothingSelected.None, L.T("Ничего не делать")) };
        foreach (var (_, label) in nothingModes) nothing.Items.Add(label);
        nothing.SelectedIndex = Math.Max(0, Array.FindIndex(nothingModes, m => m.Item1 == NothingSelected.Normalize(_cfg.WhenNothingSelected)));
        nothing.SelectedIndexChanged += (_, _) =>
        {
            _cfg.WhenNothingSelected = nothingModes[nothing.SelectedIndex].Item1;
            _cfg.SelectLineIfNothingSelected = _cfg.WhenNothingSelected != NothingSelected.None;
            Changed();
        };
        var line = Card(Glyph.Cursor, L.T("Если ничего не выделено"), L.T("Что исправлять по горячей клавише"), nothing);

        var ui = new ComboField(_t, false, S(220));
        var uiLangs = new[] { "", L.Ru, L.Uk, L.En };
        foreach (var code in uiLangs) ui.Items.Add(code.Length == 0 ? L.T("Как в Windows") : L.NameOf(code));
        ui.SelectedIndex = Math.Max(0, Array.IndexOf(uiLangs, _cfg.UiLanguage ?? ""));
        ui.SelectedIndexChanged += (_, _) =>
        {
            var code = uiLangs[ui.SelectedIndex];
            if (code == (_cfg.UiLanguage ?? "")) return;
            _cfg.UiLanguage = code;
            Changed();
            L.Set(code);
            int page = _currentPage;
            var reopen = Reopen;
            BeginInvoke(new Action(() => { Close(); reopen?.Invoke(page); })); // build the window again in the new language
        };
        var uiCard = Card(Glyph.Globe, L.T("Язык интерфейса"), "Русский · Українська · English", ui);
        var clip = Card(Glyph.Clipboard, L.T("Восстанавливать буфер обмена"), L.T("После вставки вернуть то, что было скопировано раньше"),
            Toggle(_cfg.RestoreClipboard, v => _cfg.RestoreClipboard = v));
        var notify = Card(Glyph.Bell, L.T("Уведомление «Исправлено»"), L.T("Без него об успехе скажет зелёная точка на значке в трее. Ошибки показываются всегда"),
            Toggle(_cfg.NotifySuccess, v => _cfg.NotifySuccess = v));
        var startup = new ToggleSwitch(_t, SafeStartup());
        startup.CheckedChanged += (_, _) => { try { Startup.Set(startup.Checked); } catch { /* ignore */ } };
        var auto = Card(Glyph.Power, L.T("Запускать вместе с Windows"), null, startup);

        var timeout = new ComboField(_t, false, S(120));
        int[] secs = { 3, 5, 8, 10, 15, 20 };
        foreach (var s in secs) timeout.Items.Add(L.F("{0} сек", s));
        timeout.SelectedIndex = Math.Max(0, Array.FindIndex(secs, s => s >= _cfg.TimeoutSec));
        timeout.SelectedIndexChanged += (_, _) =>
        {
            _cfg.TimeoutSec = secs[timeout.SelectedIndex];
            _cfg.TotalTimeoutSec = Math.Max(12, _cfg.TimeoutSec * 2.5);
            Changed();
        };
        var wait = Card(Glyph.Clock, L.T("Сколько ждать нейросеть"), L.T("Потом пробуется следующая из списка"), timeout);
        Join(uiCard, line, clip, notify, auto, wait);
        foreach (var c in new[] { uiCard, line, clip, notify, auto, wait }) p.Controls.Add(c);
        return p;
    }

    // ================================================================ Overview (dashboard)
    private Action? _overviewRefresh;

    private Control BuildOverview()
    {
        var p = Page(L.T("Обзор"));
        var now = DateTime.Now.Date;
        int today = _stats.OnDay(now), yesterday = _stats.OnDay(now.AddDays(-1));

        var cToday = new StatCard(_t, L.T("Исправлено сегодня"), today.ToString("N0", Ru), "", featured: true);
        if (yesterday > 0)
        {
            int pct = (int)Math.Round(Math.Abs(today - yesterday) * 100.0 / yesterday);
            if (pct == 0) cToday.Note = L.T("столько же, сколько вчера");
            else
            {
                cToday.Trend = today > yesterday ? 1 : -1;
                cToday.Note = today > yesterday ? L.F("на {0}% больше, чем вчера", pct) : L.F("на {0}% меньше, чем вчера", pct);
            }
        }
        else cToday.Note = today > 0 ? L.T("вчера — ни одного") : L.T("пока ни одного");
        var cTotal = new StatCard(_t, L.T("За всё время"), _stats.Total.ToString("N0", Ru), L.P(_stats.TotalChars, "{0:N0} символ|{0:N0} символа|{0:N0} символов"));
        var cAvg = new StatCard(_t, L.T("При наборе"), _stats.LiveWords.ToString("N0", Ru), L.T("слов в нужной раскладке"));
        int ai = _stats.ByProvider.Where(kv => kv.Key != "local").Sum(kv => kv.Value);
        var cOk = new StatCard(_t, L.T("Нейросетью"), ai.ToString("N0", Ru), L.T("по горячей клавише"));
        p.Controls.Add(new HRow(_t, S(124)).Add(cToday).Add(cTotal).Add(cAvg).Add(cOk));

        // chart + range pills
        var chart = new BarChart(_t, L.T("Исправления"));
        var week = new FluentButton(_t, L.T("7 дней")) { Segment = true, Selected = true };
        var month = new FluentButton(_t, L.T("30 дней")) { Segment = true };
        void Range(int days)
        {
            week.Selected = days == 7; month.Selected = days == 30;
            week.Invalidate(); month.Invalidate();
            var values = new int[days];
            var labels = new string[days];
            for (int i = 0; i < days; i++)
            {
                var d = now.AddDays(i - days + 1);
                values[i] = _stats.OnDay(d);
                var dn = Ru.DateTimeFormat.GetAbbreviatedDayName(d.DayOfWeek);
                labels[i] = days == 7 ? char.ToUpperInvariant(dn[0]) + dn[1..] : d.Day.ToString();
            }
            chart.SetData(values, labels, days - 1);
        }
        week.Click += (_, _) => Range(7);
        month.Click += (_, _) => Range(30);
        chart.Controls.Add(week);
        chart.Controls.Add(month);
        chart.Resize += (_, _) =>
        {
            month.Location = new Point(chart.Width - month.Width - S(20), S(14));
            week.Location = new Point(month.Left - week.Width - S(6), S(14));
        };
        Range(7);

        // right column: hotkeys + provider share
        var side = new DashCard(_t, L.T("Горячие клавиши"));
        var donut = new Donut(_t);
        var top = _stats.ByProvider.Where(kv => kv.Key != "local").OrderByDescending(kv => kv.Value).FirstOrDefault();
        int sum = _stats.ByProvider.Values.Sum();
        // No AI fixes yet: the share goes to the layout fix ("только раскладка"), not 0%.
        donut.Value = sum == 0 ? 0 : (top.Key != null ? top.Value : _stats.ByProvider.GetValueOrDefault("local")) / (double)sum;
        side.Controls.Add(donut);
        side.Paint += (_, e) =>
        {
            var g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            // Both shortcuts the same size: "undo" is the one you need in a hurry.
            TextRenderer.DrawText(g, L.T("Исправить"), Caption, new Point(S(22), S(58)), _t.Muted);
            KeyCaps.Draw(g, _t, _cfg.HotkeyFix, S(22), S(78), S(40), side.Width - S(44));
            TextRenderer.DrawText(g, L.T("Вернуть как было"), Caption, new Point(S(22), S(134)), _t.Muted);
            KeyCaps.Draw(g, _t, _cfg.HotkeyUndo, S(22), S(154), S(40), side.Width - S(44));

            var inner = new Rectangle(S(12), side.Height - S(104), side.Width - S(24), S(92));
            FillRounded(g, _t.Card, _t.Input, inner, S(14));
            TextRenderer.DrawText(g, L.T("Чаще всех исправляет"), BodyStrong, new Rectangle(inner.X + S(18), inner.Y + S(16), inner.Width - S(110), S(22)), _t.Text,
                TextFormatFlags.EndEllipsis | TextFormatFlags.SingleLine);
            var name = top.Key ?? (sum > 0 ? L.T("только раскладка") : L.T("пока нет данных"));
            TextRenderer.DrawText(g, name, Body, new Rectangle(inner.X + S(18), inner.Y + S(40), inner.Width - S(110), S(22)), _t.Text,
                TextFormatFlags.EndEllipsis | TextFormatFlags.SingleLine);
            if (sum > 0)
                TextRenderer.DrawText(g, L.T("доля всех исправлений"), Caption, new Rectangle(inner.X + S(18), inner.Y + S(62), inner.Width - S(110), S(20)), _t.Muted,
                    TextFormatFlags.EndEllipsis | TextFormatFlags.SingleLine);
        };
        side.Resize += (_, _) => donut.Location = new Point(side.Width - donut.Width - S(34), side.Height - S(104) + (S(92) - donut.Height) / 2);
        p.Controls.Add(new HRow(_t, S(330)).Add(chart, 1.8f).Add(side, 1f));

        var table = new RecentTable(_t);
        table.SetRows(_stats.Recent.Take(6));
        p.Controls.Add(table);

        _overviewRefresh = () => { side.Invalidate(); };
        return p;
    }

    private static System.Globalization.CultureInfo Ru => L.Culture; // dates and numbers in the interface language

    private static bool SafeStartup() { try { return Startup.IsEnabled; } catch { return false; } }

    private FluentButton LangChip(string text, string code)
    {
        var b = new FluentButton(_t, text, _cfg.Languages.Contains(code), _cfg.Languages.Contains(code) ? Glyph.Check : null);
        b.Width = b.PreferredWidth();
        b.Click += (_, _) =>
        {
            bool on = !_cfg.Languages.Contains(code);
            if (!on && _cfg.Languages.Count == 1) return; // keep at least one language
            if (on) _cfg.Languages.Add(code); else _cfg.Languages.Remove(code);
            b.Primary = on;
            b.Icon = on ? Glyph.Check : null;
            b.Width = b.PreferredWidth();
            b.Parent!.Size = b.Parent.PreferredSize;
            b.Parent.Parent?.PerformLayout();
            b.Invalidate();
            Changed();
        };
        return b;
    }

    // ================================================================ Providers
    // A property, not a cached field: the labels follow a language change made in this window.
    private static (string label, ProviderConfig p)[] Presets => new[]
    {
        (L.T("Google Gemini — бесплатно"), new ProviderConfig { Name = "Gemini Flash-Lite",
            BaseUrl = "https://generativelanguage.googleapis.com/v1beta/openai/", Model = "gemini-3.1-flash-lite" }),
        (L.T("Groq — бесплатно, очень быстро"), new ProviderConfig { Name = "Groq gpt-oss-120b", BaseUrl = "https://api.groq.com/openai/v1",
            Model = "openai/gpt-oss-120b", ExtraBody = new JsonObject { ["reasoning_effort"] = "low" } }),
        (L.T("OpenRouter — бесплатные модели"), new ProviderConfig { Name = "OpenRouter Gemma 4 (free)",
            BaseUrl = "https://openrouter.ai/api/v1", Model = "google/gemma-4-31b-it:free" }),
        (L.T("Другой OpenAI-совместимый API"), new ProviderConfig { Name = L.T("Мой провайдер"), BaseUrl = "https://", Model = "" }),
    };

    private static string KeyUrlFor(string baseUrl) =>
        baseUrl.Contains("googleapis") ? "https://aistudio.google.com/apikey"
        : baseUrl.Contains("groq") ? "https://console.groq.com/keys"
        : baseUrl.Contains("openrouter") ? "https://openrouter.ai/settings/keys"
        : baseUrl.Contains("deepseek") ? "https://platform.deepseek.com/api_keys"
        : "";

    private StackPanel _provPage = null!;
    private readonly List<ProviderRow> _rows = new();
    private ProviderRow? _expanded;
    private CardPanel _editor = null!;
    private TextBox _eName = null!, _eUrl = null!, _eKey = null!, _eExtra = null!;
    private ComboField _eModel = null!;
    private TextBlock _eStatus = null!;
    private FluentButton _eKeyLink = null!, _eEye = null!;
    private bool _editorLoading, _modelsLoading;
    private Action<bool> _showExtra = _ => { };
    private int _providerStartIndex;

    private Control BuildProviders()
    {
        var p = Page(L.T("Нейросети"));
        _provPage = p;
        p.Controls.Add(new InfoCard(_t,
            L.T("Нейросети пробуются сверху вниз: если первая не ответила или упёрлась в лимит, берётся следующая. ") +
            L.T("Нажмите на строку, чтобы изменить ключ или модель. Ключи хранятся только у вас в config.json."))
        { Margin = new Padding(0, 0, 0, S(10)) });

        _providerStartIndex = p.Controls.Count;
        _editor = BuildEditor();
        _editor.Visible = false;
        p.Controls.Add(_editor);
        foreach (var prov in _cfg.Providers) AddRow(prov);

        var add = new FluentButton(_t, L.T("Добавить нейросеть"), false, Glyph.Add);
        var addMenu = new ContextMenuStrip { Renderer = new FluentMenuRenderer(_t), Font = Body };
        foreach (var (label, preset) in Presets) addMenu.Items.Add(label, null, (_, _) => AddProvider(preset));
        add.Click += (_, _) => addMenu.Show(add, new Point(0, add.Height + S(2)));
        var addHolder = new Panel { Height = S(48), BackColor = _t.Back, Margin = new Padding(0, S(10), 0, 0) };
        addHolder.Controls.Add(add);
        add.Location = new Point(0, S(6));
        p.Controls.Add(addHolder);
        return p;
    }

    private void AddRow(ProviderConfig prov)
    {
        var row = new ProviderRow(_t, prov);
        row.Toggled += () => { RefreshRows(); Changed(); };
        row.Click += (_, _) => Expand(_expanded == row ? null : row);
        _rows.Add(row);
        _provPage.Controls.Add(row);
        ReorderProviderControls();
    }

    /// <summary>Puts rows in config order and the editor right under the expanded row.</summary>
    private void ReorderProviderControls()
    {
        int i = _providerStartIndex;
        foreach (var prov in _cfg.Providers)
        {
            var row = _rows.FirstOrDefault(r => r.Provider == prov);
            if (row == null) continue; // still being added
            _provPage.Controls.SetChildIndex(row, i++);
            if (row == _expanded) _provPage.Controls.SetChildIndex(_editor, i++);
        }
        if (_expanded == null) _provPage.Controls.SetChildIndex(_editor, i);
        RefreshRows();
        _provPage.PerformLayout();
    }

    private void RefreshRows()
    {
        var ordered = _cfg.Providers.Select(pv => _rows.FirstOrDefault(r => r.Provider == pv)).OfType<ProviderRow>().ToList();
        for (int k = 0; k < ordered.Count; k++)
        {
            var r = ordered[k];
            r.Priority = k + 1;
            r.Expanded = r == _expanded;
            r.Margin = new Padding(0);
            r.Invalidate();
        }
    }

    /// <summary>Opens the editor of the n-th AI provider (used for screenshots).</summary>
    public void ExpandProvider(int index) => Expand(index >= 0 && index < _rows.Count ? _rows.First(r => r.Provider == _cfg.Providers[index]) : null);

    private void Expand(ProviderRow? row)
    {
        _expanded = row;
        _editor.Visible = row != null;
        if (row != null) LoadEditor(row.Provider);
        ReorderProviderControls();
        if (row != null) _provPage.ScrollControlIntoView(_editor);
    }

    private CardPanel BuildEditor()
    {
        var ed = new CardPanel(_t) { Margin = new Padding(0, 0, 0, S(8)), Padding = new Padding(S(56), S(14), S(20), S(16)) };
        ed.Fill = Blend(_t.Card, _t.Back, 0.35f);
        var grid = new TableLayoutPanel { ColumnCount = 2, Dock = DockStyle.Fill, BackColor = Color.Transparent, AutoSize = false };
        grid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50));
        grid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50));

        Control Field(string label, Control input)
        {
            var box = new Panel { Height = S(62), Dock = DockStyle.Fill, BackColor = Color.Transparent, Margin = new Padding(0, 0, S(16), S(4)) };
            var l = new Label { Text = label, Font = Caption, ForeColor = _t.Muted, AutoSize = true, Location = new Point(0, 0), BackColor = Color.Transparent };
            input.Location = new Point(0, S(22));
            input.Anchor = AnchorStyles.Left | AnchorStyles.Right | AnchorStyles.Top;
            box.Controls.Add(l);
            box.Controls.Add(input);
            box.Resize += (_, _) => input.Width = box.Width;
            return box;
        }

        _eName = new TextBox();
        _eUrl = new TextBox();
        _eModel = new ComboField(_t, true, S(300));
        _eKey = new TextBox { UseSystemPasswordChar = true, PlaceholderText = L.T("вставьте ключ сюда") };
        _eExtra = new TextBox { PlaceholderText = L.T("{\"reasoning_effort\": \"low\"} — можно пусто") };

        grid.Controls.Add(Field(L.T("Название"), new Framed(_t, _eName, S(300))), 0, 0);
        grid.Controls.Add(Field(L.T("Модель"), _eModel), 1, 0);
        grid.Controls.Add(Field(L.T("API-ключ"), new Framed(_t, _eKey, S(300))), 0, 1);
        grid.Controls.Add(Field(L.T("Адрес API (base_url)"), new Framed(_t, _eUrl, S(300))), 1, 1);
        var extraField = Field(L.T("Доп. параметры запроса (JSON)"), new Framed(_t, _eExtra, S(300)));
        extraField.Visible = false; // hidden under "Дополнительно": most people never need it
        grid.Controls.Add(extraField, 0, 2);

        var test = new FluentButton(_t, L.T("Проверить"), true, Glyph.Play);
        _eEye = new FluentButton(_t, "", false, Glyph.View);
        new ToolTip().SetToolTip(_eEye, L.T("Показать / скрыть ключ"));
        _eKeyLink = new FluentButton(_t, L.T("Получить ключ"), false, Glyph.Open);
        var up = new FluentButton(_t, "", false, Glyph.Up);
        var down = new FluentButton(_t, "", false, Glyph.Down);
        var del = new FluentButton(_t, "", false, Glyph.Delete);
        new ToolTip().SetToolTip(up, L.T("Выше — пробовать раньше"));
        new ToolTip().SetToolTip(down, L.T("Ниже — пробовать позже"));
        new ToolTip().SetToolTip(del, L.T("Удалить"));
        test.Click += async (_, _) => await TestProviderAsync();
        _eEye.Click += (_, _) =>
        {
            _eKey.UseSystemPasswordChar = !_eKey.UseSystemPasswordChar;
            _eEye.Icon = _eKey.UseSystemPasswordChar ? Glyph.View : Glyph.Hide;
            _eEye.Invalidate();
        };
        _eKeyLink.Click += (_, _) => { var u = KeyUrlFor(_eUrl.Text); if (u != "") OpenUrl(u); };
        _eModel.DropDownOpening += (_, _) =>
        {
            if (_eModel.Items.Count == 0 && !_modelsLoading) _ = LoadModelsAsync(); // opens the list when loaded
        };
        up.Click += (_, _) => MoveProvider(-1);
        down.Click += (_, _) => MoveProvider(+1);
        del.Click += (_, _) => RemoveProvider();
        var more = new FluentButton(_t, L.T("Дополнительно"), false, Glyph.Down);

        // Move up / down / delete stay together: in a narrow window they wrap to a second line as a group
        // instead of being pushed past the edge (delete must always be reachable).
        var order = new FlowLayoutPanel { AutoSize = true, WrapContents = false, BackColor = Color.Transparent, Margin = new Padding(S(16), 0, 0, 0) };
        foreach (var b in new Control[] { up, down, del }) { b.Margin = new Padding(0, 0, S(8), 0); order.Controls.Add(b); }
        var buttons = new FlowLayoutPanel { Dock = DockStyle.Fill, WrapContents = true, BackColor = Color.Transparent, Margin = new Padding(0, S(6), 0, 0) };
        foreach (var b in new Control[] { test, _eKeyLink, _eEye, more })
        {
            b.Margin = new Padding(0, 0, S(8), S(8));
            buttons.Controls.Add(b);
        }
        buttons.Controls.Add(order);
        grid.Controls.Add(buttons, 0, 3);
        grid.SetColumnSpan(buttons, 2);

        _eStatus = new TextBlock(_t, "", Caption, _t.Muted) { Dock = DockStyle.Fill, Margin = new Padding(0, S(10), 0, 0) };
        grid.Controls.Add(_eStatus, 0, 4);
        grid.SetColumnSpan(_eStatus, 2);
        for (int r = 0; r < 5; r++) grid.RowStyles.Add(new RowStyle(SizeType.Absolute, r < 2 ? S(66) : r == 2 ? 0 : r == 3 ? S(46) : S(30)));
        ed.Controls.Add(grid);
        int baseHeight = S(66) * 2 + S(46) + S(30) + ed.Padding.Vertical + S(4);
        bool extraShown = false, wrapped = false;
        void Fit()
        {
            // One line of buttons if they fit in the editor's width, two if not.
            // Measured with the one-line gap before the group, so the answer doesn't flip once the gap goes away.
            static int W(Control c) => c.Width + c.Margin.Horizontal;
            int need = new Control[] { test, _eKeyLink, _eEye, more, up, down, del }.Sum(W) + S(16) + S(8);
            int avail = ed.Width - ed.Padding.Horizontal;
            bool wrap = avail > 0 && need > avail;
            int rowH = wrap ? S(92) : S(46);
            order.Margin = new Padding(wrap ? 0 : S(16), 0, 0, 0);
            if (wrap == wrapped && grid.RowStyles[3].Height == rowH && ed.Height == baseHeight + (extraShown ? S(66) : 0) + (wrap ? S(46) : 0)) return;
            wrapped = wrap;
            grid.RowStyles[3].Height = rowH;
            ed.Height = baseHeight + (extraShown ? S(66) : 0) + (wrap ? S(46) : 0);
            _provPage?.PerformLayout();
        }
        ed.Height = baseHeight;
        ed.AttachToPrevious = true;
        ed.Resize += (_, _) => Fit();
        _showExtra = show =>
        {
            extraShown = show;
            extraField.Visible = show;
            grid.RowStyles[2].Height = show ? S(66) : 0;
            more.Icon = show ? Glyph.Up : Glyph.Down;
            more.Invalidate();
            ed.Height = baseHeight + (show ? S(66) : 0) + (wrapped ? S(46) : 0);
            _provPage?.PerformLayout();
        };
        more.Click += (_, _) => _showExtra(!extraField.Visible);

        foreach (var c in new Control[] { _eName, _eUrl, _eKey, _eExtra })
            c.TextChanged += (_, _) => StoreEditor();
        _eModel.ValueChanged += (_, _) => StoreEditor();
        return ed;
    }

    private void LoadEditor(ProviderConfig prov)
    {
        _editorLoading = true;
        _eName.Text = prov.Name;
        _eUrl.Text = prov.BaseUrl;
        _eModel.Items.Clear();
        _eModel.Text = prov.Model;
        _eKey.Text = prov.HasKey ? prov.ApiKey : "";
        _eKey.UseSystemPasswordChar = true;
        _eEye.Icon = Glyph.View;
        _eExtra.Text = prov.ExtraBody is { Count: > 0 } ? prov.ExtraBody.ToJsonString() : "";
        _eKeyLink.Visible = KeyUrlFor(prov.BaseUrl) != "";
        _showExtra(false);
        SetStatus("", null);
        _editorLoading = false;
    }

    private void StoreEditor()
    {
        if (_editorLoading || _expanded == null) return;
        var prov = _expanded.Provider;
        prov.Name = _eName.Text.Trim();
        prov.BaseUrl = _eUrl.Text.Trim();
        prov.Model = _eModel.Text.Trim();
        prov.ApiKey = _eKey.Text.Trim();
        _eKeyLink.Visible = KeyUrlFor(prov.BaseUrl) != "";
        try
        {
            prov.ExtraBody = string.IsNullOrWhiteSpace(_eExtra.Text) ? new JsonObject() : JsonNode.Parse(_eExtra.Text)?.AsObject();
            _eExtra.ForeColor = _t.Text;
        }
        catch
        {
            _eExtra.ForeColor = _t.Bad; // invalid JSON: keep the previous value
        }
        _expanded.Invalidate();
        Changed();
    }

    private void SetStatus(string text, bool? good)
    {
        _eStatus.Text = text;
        _eStatus.Color = good == null ? _t.Muted : good.Value ? _t.Good : _t.Bad;
        _eStatus.Invalidate();
    }

    private void AddProvider(ProviderConfig preset)
    {
        var prov = new ProviderConfig
        {
            Name = preset.Name, BaseUrl = preset.BaseUrl, Model = preset.Model, Enabled = true,
            ExtraBody = preset.ExtraBody?.DeepClone().AsObject() ?? new JsonObject(),
        };
        _cfg.Providers.Add(prov);
        AddRow(prov);
        Expand(_rows.Last());
        _eKey.Focus();
        Changed();
    }

    private void RemoveProvider()
    {
        if (_expanded == null) return;
        var prov = _expanded.Provider;
        if (MessageBox.Show(this, L.F("Удалить «{0}»?", prov.Name), "Retypo", MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes) return;
        var row = _expanded;
        _cfg.Providers.Remove(prov);
        _rows.Remove(row);
        _provPage.Controls.Remove(row);
        row.Dispose();
        Expand(null);
        Changed();
    }

    private void MoveProvider(int delta)
    {
        if (_expanded == null) return;
        int i = _cfg.Providers.IndexOf(_expanded.Provider), j = i + delta;
        if (j < 0 || j >= _cfg.Providers.Count) return;
        (_cfg.Providers[i], _cfg.Providers[j]) = (_cfg.Providers[j], _cfg.Providers[i]);
        ReorderProviderControls();
        Changed();
    }

    private async Task TestProviderAsync()
    {
        if (_expanded == null) return;
        var prov = _expanded.Provider;
        if (!prov.HasKey) { SetStatus(L.T("Сначала вставьте API-ключ."), false); return; }
        SetStatus(L.T("Проверяю…"), null);
        var one = new AppConfig
        {
            Languages = _cfg.Languages.ToList(), TimeoutSec = 20, TotalTimeoutSec = 20,
            Providers = new() { new ProviderConfig { Name = prov.Name, BaseUrl = prov.BaseUrl, Model = prov.Model, ApiKey = prov.ApiKey, ExtraBody = prov.ExtraBody, Enabled = true } },
        };
        var sw = Stopwatch.StartNew();
        var row = _expanded;
        try
        {
            var (text, _) = await AiClient.CorrectAsync("ghbdtn rfr ltkf? z dxthf yt cvju ghbqnb", one);
            SetStatus(L.F("✓ Работает, ответ за {0:0.0} с:  «{1}»", sw.Elapsed.TotalSeconds, text), true);
            row.LastTest = true;
        }
        catch (Exception e)
        {
            SetStatus("✗ " + e.Message, false);
            row.LastTest = false;
        }
        row.Invalidate();
    }

    private async Task LoadModelsAsync()
    {
        if (_expanded == null) return;
        var prov = _expanded.Provider;
        if (!prov.HasKey) { SetStatus(L.T("Для списка моделей нужен API-ключ."), false); return; }
        SetStatus(L.T("Загружаю список моделей…"), null);
        _modelsLoading = true;
        try
        {
            using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(15) };
            using var req = new HttpRequestMessage(HttpMethod.Get, prov.BaseUrl.TrimEnd('/') + "/models");
            req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", prov.ResolveKey());
            using var resp = await http.SendAsync(req);
            var json = await resp.Content.ReadAsStringAsync();
            resp.EnsureSuccessStatusCode();
            using var doc = JsonDocument.Parse(json);
            string[] skip = { "tts", "whisper", "embedding", "image", "audio", "guard", "orpheus", "live" };
            var ids = doc.RootElement.GetProperty("data").EnumerateArray()
                .Select(m => m.GetProperty("id").GetString() ?? "")
                .Select(id => id.StartsWith("models/") ? id[7..] : id)
                .Where(id => id.Length > 0 && !skip.Any(id.Contains))
                .OrderBy(id => id).ToList();
            _eModel.Items.Clear();
            _eModel.Items.AddRange(ids);
            SetStatus(L.F("Моделей: {0}. Выберите в списке или впишите название.", ids.Count), null);
            if (ids.Count > 0) _eModel.ShowDropDown();
        }
        catch (Exception e)
        {
            SetStatus(L.T("✗ Не удалось получить список моделей: ") + e.Message, false);
        }
        finally
        {
            _modelsLoading = false;
        }
    }

    // ================================================================ Excluded apps
    private StackPanel _exPage = null!;
    private readonly List<SettingCard> _exCards = new();

    private Control BuildExcluded()
    {
        var p = Page(L.T("Исключения"));
        _exPage = p;
        // ---- typing-time layout fix: words and programs
        p.Controls.Add(Header(L.T("Исправление при наборе")));
        var wordBox = new TextBox { BorderStyle = BorderStyle.None, BackColor = _t.Input, ForeColor = _t.Text, Font = Body, PlaceholderText = L.T("слово, ник, термин") };
        var addWord = new FluentButton(_t, L.T("Добавить"), true, Glyph.Add);
        void AddWord()
        {
            var w = wordBox.Text.Trim().ToLowerInvariant();
            if (w.Length == 0 || w.Contains(' ') || _cfg.LiveIgnoreWords.Contains(w)) return;
            _cfg.LiveIgnoreWords.Add(w);
            wordBox.Text = "";
            RebuildLiveLists();
            Changed();
        }
        addWord.Click += (_, _) => AddWord();
        wordBox.KeyDown += (_, e) => { if (e.KeyCode == Keys.Enter) { e.SuppressKeyPress = true; AddWord(); } };
        _wordsCard = Card(Glyph.Text, L.T("Не переключать эти слова"),
            L.T("Ники, термины и слова, которые вы вернули через Ctrl+Alt+Z сразу после переключения"),
            Row(new Framed(_t, wordBox, S(200)), addWord));
        p.Controls.Add(_wordsCard);

        var livePick = AppPicker();
        var addLive = new FluentButton(_t, L.T("Добавить"), true, Glyph.Add);
        addLive.Click += (_, _) =>
        {
            var n = ExeName(livePick.Text);
            if (n.Length == 0 || _cfg.LiveExcludedApps.Contains(n, StringComparer.OrdinalIgnoreCase)) return;
            _cfg.LiveExcludedApps.Add(n);
            livePick.Text = "";
            RebuildLiveLists();
            Changed();
        };
        _liveAppsCard = Card(Glyph.Keyboard, L.T("Не исправлять при наборе в программах"),
            L.T("Горячая клавиша там работает. Добавить текущую программу можно и из меню в трее"),
            Row(livePick, addLive));
        p.Controls.Add(_liveAppsCard);
        RebuildLiveLists();

        // ---- programs where Retypo does nothing
        p.Controls.Add(Header(L.T("Программы без Retypo")));
        p.Controls.Add(Note(L.T("В этих программах горячая клавиша ничего не делает: игры, терминалы, менеджеры паролей. ") +
                            L.T("Поля для паролей Retypo пропускает везде сам.")));

        var pick = AppPicker();
        var add = new FluentButton(_t, L.T("Добавить"), true, Glyph.Add);
        add.Click += (_, _) =>
        {
            var n = ExeName(pick.Text);
            if (n.Length == 0) return;
            if (_cfg.ExcludedApps.Contains(n, StringComparer.OrdinalIgnoreCase)) return;
            _cfg.ExcludedApps.Add(n);
            pick.Text = "";
            RebuildExcluded();
            Changed();
        };
        var addCard = Card(Glyph.Add, L.T("Добавить программу"), L.T("Выберите из запущенных или впишите имя, например game.exe"),
            Row(pick, add));
        addCard.Margin = new Padding(0, 0, 0, S(14));
        p.Controls.Add(addCard);
        p.Controls.Add(Header(L.T("Сейчас исключены")));
        RebuildExcluded();
        return p;
    }

    private SettingCard _wordsCard = null!, _liveAppsCard = null!;
    private readonly List<SettingCard> _wordCards = new(), _liveAppCards = new();

    private static string ExeName(string text)
    {
        var n = text.Trim().ToLowerInvariant();
        return n.Length == 0 || n.EndsWith(".exe") ? n : n + ".exe";
    }

    /// <summary>Editable list of running programs.</summary>
    private ComboField AppPicker()
    {
        var pick = new ComboField(_t, true, S(240));
        pick.Box!.PlaceholderText = L.T("выберите или впишите имя");
        pick.DropDownOpening += (_, _) =>
        {
            if (pick.Items.Count > 0) return;
            var names = Process.GetProcesses()
                .Where(pr => { try { return pr.MainWindowHandle != IntPtr.Zero; } catch { return false; } })
                .Select(pr => pr.ProcessName.ToLowerInvariant() + ".exe")
                .Where(n => n != "retypo.exe").Distinct().OrderBy(n => n);
            foreach (var n in names) pick.Items.Add(n);
        };
        return pick;
    }

    /// <summary>The words not to switch and the programs without the typing fix, as rows under their cards.</summary>
    private void RebuildLiveLists()
    {
        void Fill(List<SettingCard> cards, SettingCard head, IEnumerable<string> items, string glyph, string tip, Action<string> remove)
        {
            foreach (var c in cards) { _exPage.Controls.Remove(c); c.Dispose(); }
            cards.Clear();
            foreach (var item in items)
            {
                var del = new FluentButton(_t, "", false, Glyph.Delete);
                new ToolTip().SetToolTip(del, tip);
                var name = item;
                del.Click += (_, _) => { remove(name); RebuildLiveLists(); Changed(); };
                var card = Card(glyph, item, null, del);
                card.MinHeight = S(48);
                cards.Add(card);
            }
            Join(new[] { head }.Concat(cards).ToArray());
            int at = _exPage.Controls.GetChildIndex(head);
            for (int i = 0; i < cards.Count; i++)
            {
                _exPage.Controls.Add(cards[i]);
                _exPage.Controls.SetChildIndex(cards[i], at + 1 + i);
            }
        }
        Fill(_wordCards, _wordsCard, _cfg.LiveIgnoreWords.OrderBy(w => w), Glyph.Text, L.T("Снова переключать это слово"),
            w => _cfg.LiveIgnoreWords.RemoveAll(x => x == w));
        Fill(_liveAppCards, _liveAppsCard, _cfg.LiveExcludedApps.OrderBy(a => a), Glyph.App, L.T("Снова исправлять в этой программе"),
            a => _cfg.LiveExcludedApps.RemoveAll(x => x == a));
        _liveAppsCard.Margin = new Padding(0, _wordCards.Count > 0 ? S(14) : 0, 0, 0); // a gap only to end the list of words above
        _exPage.PerformLayout();
    }

    private void RebuildExcluded()
    {
        foreach (var c in _exCards) { _exPage.Controls.Remove(c); c.Dispose(); }
        _exCards.Clear();
        foreach (var app in _cfg.ExcludedApps.OrderBy(a => a))
        {
            var del = new FluentButton(_t, "", false, Glyph.Delete);
            new ToolTip().SetToolTip(del, L.T("Убрать из исключений"));
            var name = app;
            del.Click += (_, _) => { _cfg.ExcludedApps.RemoveAll(a => a == name); RebuildExcluded(); Changed(); };
            var card = Card(Glyph.App, app, null, del);
            card.MinHeight = S(48);
            _exCards.Add(card);
        }
        Join(_exCards.ToArray());
        foreach (var c in _exCards) _exPage.Controls.Add(c);
        _exPage.PerformLayout();
    }

    // ================================================================ Try it
    private Control BuildTry()
    {
        var p = Page(L.T("Проверка"));
        p.Controls.Add(Note(L.T("Напишите что-нибудь с ошибками или возьмите пример и нажмите «Исправить». Используются текущие настройки.")));

        var input = new TextBox { Multiline = true, Text = "ghbdtn rfr ltkf? z dxthf yt cvju ghbqnb, ndbnnth gjcvjnhb" };
        var inFrame = new Framed(_t, input, S(600), S(150), _t.Card) { Padding = new Padding(S(18), S(14), S(18), S(14)) };
        input.Font = new Font(UiFamily, 11.5f);

        // Examples: one click fills the box, so the page shows what Retypo does without typing anything.
        var examples = new (string label, string text)[]
        {
            ("ghbdtn rfr ltkf", "ghbdtn rfr ltkf? z dxthf yt cvju ghbqnb, ndbnnth gjcvjnhb"),
            ("ну я хз че делать…", "ну я хз че делать завтра пойдем гулять или дома посидим"),
            ("руддщ bro", "руддщ bro, ырщц ьу the ащдвук"),
            ("ghbdsn ,hfnt", "ghbdsn ,hfnt, zr cghfdb&"),
        };
        var chips = examples.Select(ex =>
        {
            var b = new FluentButton(_t, ex.label);
            b.Click += (_, _) => { input.Text = ex.text; input.Focus(); input.SelectionStart = input.TextLength; };
            return (Control)b;
        }).ToArray();
        var chipRow = Row(chips);
        chipRow.Margin = new Padding(0, 0, 0, S(4));
        p.Controls.Add(chipRow);

        p.Controls.Add(new TextBlock(_t, L.T("Текст с ошибками"), Caption, _t.Muted) { Margin = new Padding(S(2), S(4), 0, S(2)) });
        p.Controls.Add(inFrame);

        var go = new FluentButton(_t, L.T("Исправить"), true, Glyph.Sparkle);
        var status = new TextBlock(_t, "", Body, _t.Muted);
        var bar = new Panel { Height = S(52), BackColor = _t.Back };
        go.Location = new Point(0, S(10));
        status.SetBounds(go.Width + S(14), S(16), S(760), S(24));
        bar.Controls.Add(go);
        bar.Controls.Add(status);
        p.Controls.Add(bar);

        var output = new RichTextBox { ReadOnly = true, DetectUrls = false, ScrollBars = RichTextBoxScrollBars.Vertical };
        var outFrame = new Framed(_t, output, S(600), S(150), _t.Card) { Padding = new Padding(S(18), S(14), S(18), S(14)) };
        output.Font = new Font(UiFamily, 11.5f);
        p.Controls.Add(new TextBlock(_t, L.T("Результат — изменённые слова подсвечены"), Caption, _t.Muted) { Margin = new Padding(S(2), S(4), 0, S(2)) });
        p.Controls.Add(outFrame);

        go.Click += async (_, _) =>
        {
            var text = input.Text.Trim();
            if (text.Length == 0) return;
            status.Text = L.T("Исправляю…");
            status.Color = _t.Muted;
            status.Invalidate();
            output.Clear();
            go.Enabled = false;
            var sw = Stopwatch.StartNew();
            try
            {
                string result = text, provider = "";
                if (_cfg.LocalLayoutFix) result = (await LayoutFixer.CreateAsync(_cfg.Languages)).Fix(result);
                var afterLayout = result;
                bool noKey = false;
                if (_cfg.UseAi)
                {
                    try { (result, provider) = await AiClient.CorrectAsync(result, _cfg); }
                    catch (NoProvidersException) { noKey = true; }
                }
                result = Casing.Apply(result, afterLayout, _cfg.Capitalization);
                ShowDiff(output, text, result);

                // What each step did: the layout fix runs here, offline; the AI fixes the rest.
                int byLayout = TextDiff.ChangedWords(text, afterLayout).Count;
                int byAi = TextDiff.ChangedWords(afterLayout, result).Count;
                var parts = new List<string> { L.F("{0:0.0} с", sw.Elapsed.TotalSeconds) };
                if (byLayout == 0 && byAi == 0) parts.Add(L.T("ошибок нет"));
                else
                {
                    if (byLayout > 0) parts.Add(L.F("раскладка: {0} сл.", byLayout));
                    if (provider.Length > 0) parts.Add(L.F("{0}: {1} сл.", provider, byAi));
                }
                if (noKey) parts.Add(L.T("нейросеть не подключена — нет ключа"));
                status.Text = "✓  " + string.Join(" · ", parts);
                status.Color = noKey ? _t.Warn : _t.Good;
            }
            catch (Exception e)
            {
                status.Text = "✗  " + e.Message;
                status.Color = _t.Bad;
            }
            finally { go.Enabled = true; }
            status.Invalidate();
        };
        return p;
    }

    /// <summary>Puts the fixed text in the box and marks the words that changed.</summary>
    private void ShowDiff(RichTextBox box, string before, string after)
    {
        box.Text = after;
        var mark = _t.TintOf(_t.On);
        foreach (var (start, length) in TextDiff.ChangedWords(before, after))
        {
            box.Select(start, length);
            box.SelectionBackColor = mark;
            box.SelectionColor = _t.Text;
        }
        box.Select(0, 0);
    }

    // ================================================================ Updates
    private void AddUpdates(StackPanel p, string version)
    {
        p.Controls.Add(Header(L.T("Обновления")));
        var button = new FluentButton(_t, L.T("Проверить"), true, Glyph.Refresh);
        var status = Card(Glyph.Refresh, "Retypo " + version, null, button);

        var mode = new ComboField(_t, false, S(220));
        var modes = new[] { (UpdateModes.Auto, L.T("Автоматически")), (UpdateModes.Ask, L.T("Спрашивать")), (UpdateModes.Off, L.T("Не проверять")) };
        foreach (var (_, label) in modes) mode.Items.Add(label);
        mode.SelectedIndex = Math.Max(0, Array.FindIndex(modes, m => m.Item1 == UpdateModes.Normalize(_cfg.UpdateMode)));
        string ModeText() => UpdateModes.Normalize(_cfg.UpdateMode) switch
        {
            UpdateModes.Auto => Updater.CanInstallSilently
                ? L.T("Скачиваются и ставятся сами, Retypo просто перезапустится")
                : L.T("Скачиваются сами; установить — одним нажатием (Windows спросит права администратора)"),
            UpdateModes.Off => L.T("Проверяйте вручную кнопкой выше"),
            _ => L.T("Retypo покажет уведомление, а вы решите, когда обновиться"),
        };
        var modeCard = Card(Glyph.Settings, L.T("Как обновляться"), ModeText(), mode);
        mode.SelectedIndexChanged += (_, _) =>
        {
            _cfg.UpdateMode = modes[mode.SelectedIndex].Item1;
            modeCard.Description = ModeText();
            Changed();
        };

        var notes = Card(Glyph.Open, L.T("Что нового"), L.T("Список изменений и все версии на GitHub"), null);
        notes.Clickable = true;
        notes.Cursor = Cursors.Hand;
        notes.Click += (_, _) => OpenUrl(Retypo.Updates.ReleaseManifest.ReleasesPage);

        void Refresh()
        {
            if (IsDisposed) return;
            var u = _updater;
            string title = "Retypo " + version + L.T(" — последняя версия"), desc, text = L.T("Проверить");
            bool enabled = u != null;
            string checkedAt = u?.LastCheck is DateTime t ? L.F("Проверено в {0:HH:mm}", t) : L.T("Ещё не проверялось");
            switch (u?.State ?? Updater.Phase.Idle)
            {
                case Updater.Phase.Checking:
                    desc = L.T("Проверяю GitHub…"); enabled = false; break;
                case Updater.Phase.Available:
                    title = L.F("Доступна версия {0}", u!.Latest!.Version.ToString(3));
                    desc = L.F("У вас {0}. Обновление подписано разработчиком и проверяется перед установкой", version);
                    text = L.T("Скачать и установить"); break;
                case Updater.Phase.Downloading:
                    title = L.F("Скачиваю версию {0}", u!.Latest!.Version.ToString(3));
                    desc = $"{u.Percent}%"; text = L.T("Скачиваю…"); enabled = false; break;
                case Updater.Phase.Ready:
                    title = L.F("Версия {0} готова к установке", u!.Latest!.Version.ToString(3));
                    desc = (u.Error != null ? u.Error + ". " : "") + (Updater.CanInstallSilently
                        ? L.T("Retypo перезапустится за секунду")
                        : L.T("Windows спросит права администратора, потому что программа стоит в Program Files"));
                    text = L.T("Установить"); break;
                case Updater.Phase.Failed:
                    title = L.T("Не удалось обновиться");
                    desc = u!.Error ?? L.T("неизвестная ошибка"); break;
                default:
                    desc = u == null ? L.T("Проверка обновлений недоступна в этом окне") : checkedAt; break;
            }
            status.Title = title;
            status.Description = desc;
            button.Text = text;
            button.Width = button.PreferredWidth();
            button.Enabled = enabled;
            status.PerformLayout();
            status.Invalidate();
        }

        button.Click += async (_, _) =>
        {
            if (_updater == null) return;
            switch (_updater.State)
            {
                case Updater.Phase.Available:
                    await _updater.DownloadAsync();
                    if (_updater.State == Updater.Phase.Ready) _installUpdate?.Invoke();
                    break;
                case Updater.Phase.Ready:
                    _installUpdate?.Invoke();
                    break;
                default:
                    await _updater.CheckAsync();
                    break;
            }
        };
        if (_updater != null)
        {
            _updater.Changed += Refresh;
            FormClosed += (_, _) => _updater.Changed -= Refresh;
        }
        Refresh();

        Join(status, modeCard, notes);
        foreach (var c in new[] { status, modeCard, notes }) p.Controls.Add(c);
    }

    // ================================================================ About
    private Control BuildAbout()
    {
        var p = Page(L.T("О программе"));
        var hero = new CardPanel(_t) { Height = S(120) };
        string version = typeof(SettingsForm).Assembly.GetName().Version?.ToString(3) ?? "";
        hero.Paint += (_, e) =>
        {
            var g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            AppIcon.Draw(g, new Rectangle(S(22), S(26), S(68), S(68)), true);
            TextRenderer.DrawText(g, "Retypo", Subtitle, new Point(S(110), S(24)), _t.Text);
            TextRenderer.DrawText(g, L.T("Версия ") + version, Caption, new Point(S(111), S(52)), _t.Muted);
            TextRenderer.DrawText(g, L.T("Исправляет раскладку, опечатки и пунктуацию в русском, украинском и английском тексте по горячей клавише."),
                Body, new Rectangle(S(110), S(74), hero.Width - S(130), S(40)), _t.Text, TextFormatFlags.WordBreak);
        };
        p.Controls.Add(hero);

        AddUpdates(p, version);

        p.Controls.Add(Header(L.T("Приватность")));
        var priv = Card(Glyph.Shield, L.T("Текст уходит в выбранную нейросеть"),
            L.T("Google, Groq или OpenRouter получают текст, который вы исправляете. Не исправляйте пароли и секреты. ") +
            L.T("Бесплатные тарифы могут использовать запросы для обучения моделей. Исправление раскладки работает локально."), null);
        p.Controls.Add(priv);

        p.Controls.Add(Header(L.T("Ссылки")));
        SettingCard Link(string icon, string title, string desc, string url)
        {
            var c = Card(icon, title, desc, null);
            c.Clickable = true;
            c.Cursor = Cursors.Hand;
            c.Click += (_, _) => OpenUrl(url);
            return c;
        }
        var gh = Link(Glyph.Code, L.T("Исходный код"), "github.com/fisspariee/retypo", "https://github.com/fisspariee/retypo");
        var cfg = Link(Glyph.Settings, L.T("Открыть config.json"), L.T("Все настройки и ключи в одном файле"), AppConfig.ConfigPath);
        var dir = Link(Glyph.Folder, L.T("Открыть папку с настройками"), L.T("config.json, статистика и журнал retypo.log (без вашего текста)"), AppConfig.AppDir);
        Join(gh, cfg, dir);
        foreach (var c in new[] { gh, cfg, dir }) p.Controls.Add(c);

        p.Controls.Add(Header(L.T("Благодарности")));
        p.Controls.Add(Card(Glyph.Heart, "wordfreq", L.T("Частотные словари для исправления раскладки — Robyn Speer, CC BY-SA 4.0"), null));
        return p;
    }
}

/// <summary>Provider row in the AI list: priority, avatar, name, model, key status, on/off switch.</summary>
internal sealed class ProviderRow : Panel, IAutoHeight
{
    private readonly Theme _t;
    private readonly ToggleSwitch _toggle;
    private bool _hover;
    public ProviderConfig Provider { get; }
    public int Priority { get; set; }
    public bool Expanded { get; set; }
    public bool? LastTest { get; set; }
    public event Action? Toggled;

    private static readonly Font AvatarFont = new(Theme.UiFamily, 10.5f, FontStyle.Bold);
    private static readonly Font AvatarFontSmall = new(Theme.UiFamily, 8.5f, FontStyle.Bold);

    public ProviderRow(Theme t, ProviderConfig p)
    {
        _t = t;
        Provider = p;
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw | ControlStyles.UserPaint, true);
        BackColor = t.Card;
        Margin = new Padding(0);
        Cursor = Cursors.Hand;
        _toggle = new ToggleSwitch(t, p.Enabled);
        _toggle.CheckedChanged += (_, _) => { Provider.Enabled = _toggle.Checked; Invalidate(); Toggled?.Invoke(); };
        Controls.Add(_toggle);
    }

    public int HeightFor(int width) => S(74);

    protected override void OnLayout(LayoutEventArgs levent)
    {
        base.OnLayout(levent);
        _toggle.Location = new Point(Width - _toggle.Width - S(52), (Height - _toggle.Height) / 2);
    }

    protected override void OnMouseEnter(EventArgs e) { _hover = true; Invalidate(); base.OnMouseEnter(e); }
    protected override void OnMouseLeave(EventArgs e) { _hover = false; Invalidate(); base.OnMouseLeave(e); }

    private (string letter, Color color) Avatar()
    {
        var u = Provider.BaseUrl;
        if (u.Contains("googleapis")) return ("G", Color.FromArgb(66, 133, 244));
        if (u.Contains("groq")) return ("Gr", Color.FromArgb(245, 80, 54));
        if (u.Contains("openrouter")) return ("OR", Color.FromArgb(124, 92, 255));
        if (u.Contains("deepseek")) return ("D", Color.FromArgb(77, 107, 254));
        return ("AI", Color.FromArgb(120, 120, 120));
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        PaintBack(g, BackOf(Parent, _t.Back), ClientRectangle);
        int radius = Theme.CardRadius;
        FillRounded(g, _hover ? _t.CardHover : _t.Card, _t.CardBorder, new Rectangle(0, 0, Width, Height + (Expanded ? radius : 0)), radius);

        TextRenderer.DrawText(g, Priority.ToString(), Theme.Caption, new Rectangle(S(8), 0, S(20), Height), _t.Disabled,
            TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);

        var (letter, _) = Avatar();
        var av = new Rectangle(S(34), (Height - S(36)) / 2, S(36), S(36));
        var color = Provider.Enabled ? _t.Ink : _t.Input;
        using (var b = new SolidBrush(color)) g.FillEllipse(b, av);
        TextRenderer.DrawText(g, letter, letter.Length > 1 ? AvatarFontSmall : AvatarFont, av, Provider.Enabled ? _t.InkText : _t.Muted,
            TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);

        // Loud only where something needs you: no key or a failed test. "Key present" stays quiet.
        var under = _hover ? _t.CardHover : _t.Card;
        string chip; Color fill, fg;
        if (!Provider.HasKey) { chip = L.T("Нет ключа"); fill = _t.TintOf(_t.Warn, under); fg = _t.Warn; }
        else if (LastTest == false) { chip = L.T("Ошибка"); fill = _t.TintOf(_t.Bad, under); fg = _t.Bad; }
        else if (LastTest == true) { chip = L.T("Работает"); fill = _t.TintOf(_t.Good, under); fg = _t.Good; }
        else { chip = L.T("Ключ есть"); fill = _t.Input; fg = _t.Muted; }
        if (!Provider.Enabled) { fill = _t.Input; fg = _t.Disabled; } // switched off: nothing here asks for attention
        var chipSize = TextRenderer.MeasureText(chip, Theme.Caption);
        var chipRect = new Rectangle(_toggle.Left - Math.Max(S(84), chipSize.Width + S(24)) - S(28), (Height - S(26)) / 2, Math.Max(S(84), chipSize.Width + S(24)), S(26));
        FillRounded(g, fill, Color.Empty, chipRect, S(13));
        TextRenderer.DrawText(g, chip, Theme.Caption, chipRect, fg, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);

        // Name and model stop before the chip: a long name gets "…" instead of running under it.
        int x = S(84), textW = Math.Max(S(40), chipRect.Left - S(14) - x);
        const TextFormatFlags oneLine = TextFormatFlags.EndEllipsis | TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix;
        var name = string.IsNullOrWhiteSpace(Provider.Name) ? L.T("(без названия)") : L.T(Provider.Name); // preset names are translated
        TextRenderer.DrawText(g, name, Theme.Body, new Rectangle(x, S(14), textW, S(22)), Provider.Enabled ? _t.Text : _t.Disabled, oneLine);
        var model = string.IsNullOrWhiteSpace(Provider.Model) ? L.T("модель не указана") : Provider.Model;
        TextRenderer.DrawText(g, model, Theme.Caption, new Rectangle(x, S(37), textW, S(20)), Provider.Enabled ? _t.Muted : _t.Disabled, oneLine);

        TextRenderer.DrawText(g, Expanded ? Glyph.Up : Glyph.Down, Theme.Icon12, new Rectangle(Width - S(40), 0, S(24), Height), _t.Muted,
            TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
    }
}

/// <summary>Pill in the header: "Включён · Ctrl+Alt+F" with a small switch, so it reads as something you can click.</summary>
internal sealed class StatusPill : FluentControl
{
    private string _hotkey;
    public bool On { get; private set; }
    public event Action<bool>? Toggled;

    public StatusPill(Theme t, bool on, string hotkey) : base(t)
    {
        On = on;
        _hotkey = hotkey;
        Cursor = Cursors.Hand;
        TabStop = true;
        Height = S(42);
        Fit();
        AccessibleRole = AccessibleRole.CheckButton;
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        if (e.KeyCode is Keys.Space or Keys.Enter) OnClick(EventArgs.Empty);
        base.OnKeyDown(e);
    }

    public string Hotkey { get => _hotkey; set { _hotkey = value; Fit(); Invalidate(); } }

    private string Label => On ? L.F("Включён · {0}", _hotkey) : L.T("Выключен");

    private void Fit() => Width = S(20) + TextRenderer.MeasureText(Label, Theme.Body).Width + S(14) + S(34) + S(14);

    protected override void OnClick(EventArgs e)
    {
        base.OnClick(e);
        On = !On;
        Fit();
        Invalidate();
        Toggled?.Invoke(On);
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        Prepare(g);
        PaintBack(g, BackOf(Parent, T.Back), ClientRectangle);
        var card = Hover ? T.CardHover : T.Card;
        Theme.FillRounded(g, card, Color.Empty, new Rectangle(0, 0, Width, Height), Height / 2);
        TextRenderer.DrawText(g, Label, Theme.Body, new Rectangle(S(20), 0, Width - S(68), Height), On ? T.Text : T.Muted,
            TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding | TextFormatFlags.SingleLine);
        // the small switch at the right end
        int tw = S(34), th = S(20);
        var track = new Rectangle(Width - S(14) - tw, (Height - th) / 2, tw, th);
        Theme.FillRounded(g, On ? T.On : card, On ? T.On : T.Muted, track, th / 2);
        int d = On ? S(14) : S(12);
        int cx = On ? track.Right - th / 2 : track.Left + th / 2;
        using (var b = new SolidBrush(On ? T.OnText : T.Muted)) g.FillEllipse(b, cx - d / 2, track.Top + (th - d) / 2, d, d);
        if (Focused && ShowFocusCues)
            using (var pen = new Pen(T.Text, 1.5f)) using (var p = Theme.Rounded(new RectangleF(1.5f, 1.5f, Width - 3, Height - 3), Height / 2 - 1)) g.DrawPath(pen, p);
    }
}

/// <summary>Grey note with an info icon whose height follows its text, so nothing is cut off in a narrow window.</summary>
internal sealed class InfoCard : CardPanel, IAutoHeight
{
    private readonly Theme _t;
    private readonly string _text;
    private const TextFormatFlags Wrap = TextFormatFlags.WordBreak | TextFormatFlags.NoPrefix;

    public InfoCard(Theme t, string text) : base(t)
    {
        _t = t;
        _text = text;
        Fill = t.Input;
        Height = S(64);
    }

    private int TextWidth(int width) => Math.Max(S(100), width - S(72));

    public int HeightFor(int width) =>
        Math.Max(S(64), TextRenderer.MeasureText(_text, Caption, new Size(TextWidth(width), int.MaxValue), Wrap).Height + S(26));

    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e);
        TextRenderer.DrawText(e.Graphics, Glyph.Info, Icon16, new Rectangle(S(18), 0, S(24), Height), _t.Accent,
            TextFormatFlags.VerticalCenter | TextFormatFlags.HorizontalCenter);
        TextRenderer.DrawText(e.Graphics, _text, Caption, new Rectangle(S(54), 0, TextWidth(Width), Height), _t.Text, Wrap | TextFormatFlags.VerticalCenter);
    }
}
