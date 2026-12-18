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
using static FixIt.Theme;

namespace FixIt;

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
    private readonly Theme _t = Theme.Current();
    private readonly Panel _content = new() { Dock = DockStyle.Fill };
    private readonly List<(NavItem nav, Control page)> _pages = new();
    private readonly Timer _saveTimer = new() { Interval = 500 };
    private bool _loading = true;

    /// <summary>Show without taking focus (used for screenshots in tests).</summary>
    public bool NoActivate { get; set; }
    protected override bool ShowWithoutActivation => NoActivate;

    public SettingsForm(AppConfig current, Action<AppConfig>? apply = null, Func<bool>? getEnabled = null,
                        Action<bool>? setEnabled = null, int startPage = 0)
    {
        _cfg = Clone(current);
        _apply = apply;
        _getEnabled = getEnabled;
        _setEnabled = setEnabled;

        Text = "FixIt — настройки";
        Font = Body;
        AutoScaleMode = AutoScaleMode.None;
        StartPosition = FormStartPosition.CenterScreen;
        ClientSize = new Size(S(1080), S(720));
        MinimumSize = new Size(S(900), S(560));
        BackColor = _t.Back;
        ForeColor = _t.Text;
        try { Icon = Icon.ExtractAssociatedIcon(Environment.ProcessPath!); } catch { /* no icon */ }

        Controls.Add(_content);
        Controls.Add(BuildSidebar());

        AddPage(Glyph.Home, "Основное", BuildGeneral());
        AddPage(Glyph.Robot, "Нейросети", BuildProviders());
        AddPage(Glyph.Blocked, "Исключения", BuildExcluded());
        AddPage(Glyph.Edit, "Проверка", BuildTry());
        AddPage(Glyph.Info, "О программе", BuildAbout());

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
            _cfg.Save();
            SavedAny = true;
            _apply?.Invoke(Clone(_cfg));
        }
        catch (Exception e)
        {
            MessageBox.Show(this, "Не удалось сохранить настройки: " + e.Message, "FixIt", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
    }

    // ================================================================ chrome
    private Panel _navList = null!;

    private Control BuildSidebar()
    {
        var side = new Panel { Dock = DockStyle.Left, Width = S(280), BackColor = _t.Back, Padding = new Padding(S(12), S(14), S(8), S(12)) };

        var head = new Panel { Dock = DockStyle.Top, Height = S(78), BackColor = _t.Back };
        head.Paint += (_, e) =>
        {
            var g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            AppIcon.Draw(g, new Rectangle(S(8), S(12), S(40), S(40)), true);
            TextRenderer.DrawText(g, "FixIt", Subtitle, new Point(S(60), S(12)), _t.Text);
            TextRenderer.DrawText(g, "исправление текста", Caption, new Point(S(61), S(36)), _t.Muted);
        };

        _navList = new Panel { Dock = DockStyle.Fill, BackColor = _t.Back };
        var foot = new Label
        {
            Dock = DockStyle.Bottom, Height = S(24), ForeColor = _t.Disabled, Font = Caption,
            Text = "Версия " + (typeof(SettingsForm).Assembly.GetName().Version?.ToString(3) ?? ""),
            Padding = new Padding(S(10), 0, 0, 0),
        };
        side.Controls.Add(_navList);
        side.Controls.Add(foot);
        side.Controls.Add(head);
        return side;
    }

    private void AddPage(string icon, string title, Control page)
    {
        var item = new NavItem(_t, icon, title) { Width = S(256), Location = new Point(0, _pages.Count * S(40)) };
        int index = _pages.Count;
        item.Click += (_, _) => ShowPage(index);
        _navList.Controls.Add(item);
        page.Dock = DockStyle.Fill;
        page.Visible = false;
        _content.Controls.Add(page);
        _pages.Add((item, page));
    }

    public int PageCount => _pages.Count;

    public void ShowPage(int index)
    {
        if (index < 0 || index >= _pages.Count) index = 0;
        for (int i = 0; i < _pages.Count; i++)
        {
            _pages[i].page.Visible = i == index;
            _pages[i].nav.Selected = i == index;
        }
    }

    // ================================================================ building blocks
    private StackPanel Page(string title)
    {
        var p = new StackPanel { BackColor = _t.Back, Padding = new Padding(S(28), S(18), S(36), S(28)), Gap = S(4), MaxContentWidth = S(980) };
        p.Controls.Add(new TextBlock(_t, title, PageTitle) { Margin = new Padding(0, 0, 0, S(14)) });
        return p;
    }

    private TextBlock Header(string text) => new(_t, text, BodyStrong) { Margin = new Padding(S(2), S(18), 0, S(4)) };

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
        var p = Page("Основное");

        // Status header, like the module header in PowerToys.
        var hero = new CardPanel(_t) { Height = S(112), Margin = new Padding(0, 0, 0, S(4)) };
        var heroToggle = new ToggleSwitch(_t, _getEnabled?.Invoke() ?? true);
        heroToggle.CheckedChanged += (_, _) => { _setEnabled?.Invoke(heroToggle.Checked); hero.Invalidate(); };
        hero.Controls.Add(heroToggle);
        hero.Resize += (_, _) => heroToggle.Location = new Point(hero.Width - heroToggle.Width - S(20), (hero.Height - heroToggle.Height) / 2);
        hero.Paint += (_, e) =>
        {
            var g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            AppIcon.Draw(g, new Rectangle(S(22), S(24), S(64), S(64)), heroToggle.Checked);
            bool on = heroToggle.Checked;
            TextRenderer.DrawText(g, on ? "FixIt работает" : "FixIt на паузе", Subtitle, new Point(S(104), S(26)), _t.Text);
            var sub = on ? $"Выделите текст и нажмите {Hotkey.Pretty(_cfg.HotkeyFix)}. Вернуть как было — {Hotkey.Pretty(_cfg.HotkeyUndo)}."
                         : "Горячие клавиши сейчас ничего не делают.";
            TextRenderer.DrawText(g, sub, Body, new Rectangle(S(104), S(56), hero.Width - S(240), S(40)), _t.Muted, TextFormatFlags.WordBreak);
        };
        p.Controls.Add(hero);

        p.Controls.Add(Header("Горячие клавиши"));
        var fix = new HotkeyBox { Value = _cfg.HotkeyFix };
        var undo = new HotkeyBox { Value = _cfg.HotkeyUndo };
        var fixCard = Card(Glyph.Keyboard, "Исправить текст", "Выделите текст или просто допишите строку и нажмите сочетание", new Framed(_t, fix, S(200)));
        var undoCard = Card(Glyph.Undo, "Вернуть как было", "Отменяет последнее исправление (в том же окне, 5 минут)", new Framed(_t, undo, S(200)));
        void HotkeyChanged(HotkeyBox box, bool isFix)
        {
            var other = isFix ? _cfg.HotkeyUndo : _cfg.HotkeyFix;
            if (string.Equals(box.Value, other, StringComparison.OrdinalIgnoreCase))
            {
                box.Value = isFix ? _cfg.HotkeyFix : _cfg.HotkeyUndo;
                (isFix ? fixCard : undoCard).Description = "Это сочетание уже занято другой командой FixIt";
                return;
            }
            if (isFix) _cfg.HotkeyFix = box.Value; else _cfg.HotkeyUndo = box.Value;
            hero.Invalidate();
            Changed();
        }
        fix.ValueChanged += (_, _) => HotkeyChanged(fix, true);
        undo.ValueChanged += (_, _) => HotkeyChanged(undo, false);
        Join(fixCard, undoCard);
        p.Controls.Add(fixCard);
        p.Controls.Add(undoCard);

        p.Controls.Add(Header("Что исправлять"));
        var layout = Card(Glyph.Globe, "Неправильная раскладка", "ghbdtn → привет, руддщ → hello. Работает без интернета",
            Toggle(_cfg.LocalLayoutFix, v => _cfg.LocalLayoutFix = v));
        var ai = Card(Glyph.Sparkle, "Опечатки и пунктуация", "Запятые, точки, опечатки — через нейросеть",
            Toggle(_cfg.UseAi, v => _cfg.UseAi = v));

        var casing = new ComboField(_t, false, S(220));
        var casingModes = new[] { (Casing.Auto, "По правилам"), (Casing.Keep, "Как я написал"), (Casing.Lower, "Всё строчными") };
        foreach (var (_, label) in casingModes) casing.Items.Add(label);
        casing.SelectedIndex = Math.Max(0, Array.FindIndex(casingModes, m => m.Item1 == Casing.Normalize(_cfg.Capitalization)));
        casing.SelectedIndexChanged += (_, _) => { _cfg.Capitalization = casingModes[casing.SelectedIndex].Item1; Changed(); };
        var caps = Card(Glyph.Font, "Заглавные буквы", "По правилам — «Привет, как дела?». Как я написал — регистр не трогается. Или всё строчными",
            casing);

        var langs = Row(LangChip("Русский", "ru"), LangChip("Українська", "uk"), LangChip("English", "en"));
        var lang = Card(Glyph.Text, "Языки", "Какие языки распознавать и исправлять", langs);
        Join(layout, ai, caps, lang);
        foreach (var c in new[] { layout, ai, caps, lang }) p.Controls.Add(c);

        p.Controls.Add(Header("Поведение"));
        var line = Card(Glyph.Cursor, "Если ничего не выделено", "Брать строку от начала до курсора",
            Toggle(_cfg.SelectLineIfNothingSelected, v => _cfg.SelectLineIfNothingSelected = v));
        var clip = Card(Glyph.Clipboard, "Восстанавливать буфер обмена", "После вставки вернуть то, что было скопировано раньше",
            Toggle(_cfg.RestoreClipboard, v => _cfg.RestoreClipboard = v));
        var notify = Card(Glyph.Bell, "Уведомление «Исправлено»", "Ошибки показываются всегда",
            Toggle(_cfg.NotifySuccess, v => _cfg.NotifySuccess = v));
        var startup = new ToggleSwitch(_t, SafeStartup());
        startup.CheckedChanged += (_, _) => { try { Startup.Set(startup.Checked); } catch { /* ignore */ } };
        var auto = Card(Glyph.Power, "Запускать вместе с Windows", null, startup);

        var timeout = new ComboField(_t, false, S(120));
        int[] secs = { 3, 5, 8, 10, 15, 20 };
        foreach (var s in secs) timeout.Items.Add($"{s} сек");
        timeout.SelectedIndex = Math.Max(0, Array.FindIndex(secs, s => s >= _cfg.TimeoutSec));
        timeout.SelectedIndexChanged += (_, _) =>
        {
            _cfg.TimeoutSec = secs[timeout.SelectedIndex];
            _cfg.TotalTimeoutSec = Math.Max(12, _cfg.TimeoutSec * 2.5);
            Changed();
        };
        var wait = Card(Glyph.Clock, "Сколько ждать нейросеть", "Потом пробуется следующая из списка", timeout);
        Join(line, clip, notify, auto, wait);
        foreach (var c in new[] { line, clip, notify, auto, wait }) p.Controls.Add(c);
        return p;
    }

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
    private static readonly (string label, ProviderConfig p)[] Presets =
    {
        ("Google Gemini — бесплатно", new ProviderConfig { Name = "Gemini Flash-Lite",
            BaseUrl = "https://generativelanguage.googleapis.com/v1beta/openai/", Model = "gemini-3.1-flash-lite" }),
        ("Groq — бесплатно, очень быстро", new ProviderConfig { Name = "Groq gpt-oss-120b", BaseUrl = "https://api.groq.com/openai/v1",
            Model = "openai/gpt-oss-120b", ExtraBody = new JsonObject { ["reasoning_effort"] = "low" } }),
        ("OpenRouter — бесплатные модели", new ProviderConfig { Name = "OpenRouter Gemma 4 (free)",
            BaseUrl = "https://openrouter.ai/api/v1", Model = "google/gemma-4-31b-it:free" }),
        ("Другой OpenAI-совместимый API", new ProviderConfig { Name = "Мой провайдер", BaseUrl = "https://", Model = "" }),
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
    private int _providerStartIndex;

    private Control BuildProviders()
    {
        var p = Page("Нейросети");
        _provPage = p;
        var info = new CardPanel(_t) { Fill = Blend(_t.Card, _t.Accent, _t.Dark ? 0.12f : 0.08f), Height = S(64), Margin = new Padding(0, 0, 0, S(10)) };
        info.Paint += (_, e) =>
        {
            TextRenderer.DrawText(e.Graphics, Glyph.Info, Icon16, new Rectangle(S(18), 0, S(24), info.Height), _t.Accent,
                TextFormatFlags.VerticalCenter | TextFormatFlags.HorizontalCenter);
            TextRenderer.DrawText(e.Graphics,
                "Нейросети пробуются сверху вниз: если первая не ответила или упёрлась в лимит, берётся следующая. " +
                "Нажмите на строку, чтобы изменить ключ или модель. Ключи хранятся только у вас в config.json.",
                Caption, new Rectangle(S(54), S(12), info.Width - S(72), info.Height - S(20)), _t.Text, TextFormatFlags.WordBreak | TextFormatFlags.VerticalCenter);
        };
        p.Controls.Add(info);

        _providerStartIndex = p.Controls.Count;
        _editor = BuildEditor();
        _editor.Visible = false;
        p.Controls.Add(_editor);
        foreach (var prov in _cfg.Providers) AddRow(prov);

        var add = new FluentButton(_t, "Добавить нейросеть", false, Glyph.Add);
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
        _eKey = new TextBox { UseSystemPasswordChar = true, PlaceholderText = "вставьте ключ сюда" };
        _eExtra = new TextBox { PlaceholderText = "{\"reasoning_effort\": \"low\"} — можно пусто" };

        grid.Controls.Add(Field("Название", new Framed(_t, _eName, S(300))), 0, 0);
        grid.Controls.Add(Field("Модель", _eModel), 1, 0);
        grid.Controls.Add(Field("API-ключ", new Framed(_t, _eKey, S(300))), 0, 1);
        grid.Controls.Add(Field("Адрес API (base_url)", new Framed(_t, _eUrl, S(300))), 1, 1);
        grid.Controls.Add(Field("Доп. параметры запроса (JSON)", new Framed(_t, _eExtra, S(300))), 0, 2);

        var test = new FluentButton(_t, "Проверить", true, Glyph.Play);
        _eEye = new FluentButton(_t, "", false, Glyph.View);
        new ToolTip().SetToolTip(_eEye, "Показать / скрыть ключ");
        _eKeyLink = new FluentButton(_t, "Получить ключ", false, Glyph.Open);
        var up = new FluentButton(_t, "", false, Glyph.Up);
        var down = new FluentButton(_t, "", false, Glyph.Down);
        var del = new FluentButton(_t, "", false, Glyph.Delete);
        new ToolTip().SetToolTip(up, "Выше — пробовать раньше");
        new ToolTip().SetToolTip(down, "Ниже — пробовать позже");
        new ToolTip().SetToolTip(del, "Удалить");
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

        var buttons = new FlowLayoutPanel { Dock = DockStyle.Fill, WrapContents = false, BackColor = Color.Transparent, Margin = new Padding(0, S(6), 0, 0) };
        foreach (var b in new Control[] { test, _eKeyLink, _eEye, up, down, del })
        {
            b.Margin = new Padding(b == up ? S(24) : 0, 0, S(8), 0);
            buttons.Controls.Add(b);
        }
        grid.Controls.Add(buttons, 0, 3);
        grid.SetColumnSpan(buttons, 2);

        _eStatus = new TextBlock(_t, "", Caption, _t.Muted) { Dock = DockStyle.Fill, Margin = new Padding(0, S(10), 0, 0) };
        grid.Controls.Add(_eStatus, 0, 4);
        grid.SetColumnSpan(_eStatus, 2);
        for (int r = 0; r < 5; r++) grid.RowStyles.Add(new RowStyle(SizeType.Absolute, r < 3 ? S(66) : r == 3 ? S(46) : S(30)));
        ed.Controls.Add(grid);
        ed.Height = S(66) * 3 + S(46) + S(30) + ed.Padding.Vertical + S(4);
        ed.AttachToPrevious = true;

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
        if (MessageBox.Show(this, $"Удалить «{prov.Name}»?", "FixIt", MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes) return;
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
        if (!prov.HasKey) { SetStatus("Сначала вставьте API-ключ.", false); return; }
        SetStatus("Проверяю…", null);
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
            SetStatus($"✓ Работает, ответ за {sw.Elapsed.TotalSeconds:0.0} с:  «{text}»", true);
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
        if (!prov.HasKey) { SetStatus("Для списка моделей нужен API-ключ.", false); return; }
        SetStatus("Загружаю список моделей…", null);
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
            SetStatus($"Моделей: {ids.Count}. Выберите в списке или впишите название.", null);
            if (ids.Count > 0) _eModel.ShowDropDown();
        }
        catch (Exception e)
        {
            SetStatus("✗ Не удалось получить список моделей: " + e.Message, false);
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
        var p = Page("Исключения");
        _exPage = p;
        p.Controls.Add(Note("В этих программах горячая клавиша ничего не делает: игры, терминалы, менеджеры паролей. " +
                            "Поля для паролей FixIt пропускает везде сам."));

        var pick = new ComboField(_t, true, S(240));
        pick.Box!.PlaceholderText = "game.exe";
        pick.DropDownOpening += (_, _) =>
        {
            if (pick.Items.Count > 0) return;
            var names = Process.GetProcesses()
                .Where(pr => { try { return pr.MainWindowHandle != IntPtr.Zero; } catch { return false; } })
                .Select(pr => pr.ProcessName.ToLowerInvariant() + ".exe")
                .Where(n => n != "fixit.exe").Distinct().OrderBy(n => n);
            foreach (var n in names) pick.Items.Add(n);
        };
        var add = new FluentButton(_t, "Добавить", true, Glyph.Add);
        add.Click += (_, _) =>
        {
            var n = pick.Text.Trim().ToLowerInvariant();
            if (n.Length == 0) return;
            if (!n.EndsWith(".exe")) n += ".exe";
            if (_cfg.ExcludedApps.Contains(n, StringComparer.OrdinalIgnoreCase)) return;
            _cfg.ExcludedApps.Add(n);
            pick.Text = "";
            RebuildExcluded();
            Changed();
        };
        var addCard = Card(Glyph.Add, "Добавить программу", "Выберите из запущенных или впишите имя, например game.exe",
            Row(pick, add));
        addCard.Margin = new Padding(0, 0, 0, S(14));
        p.Controls.Add(addCard);
        p.Controls.Add(Header("Сейчас исключены"));
        RebuildExcluded();
        return p;
    }

    private void RebuildExcluded()
    {
        foreach (var c in _exCards) { _exPage.Controls.Remove(c); c.Dispose(); }
        _exCards.Clear();
        foreach (var app in _cfg.ExcludedApps.OrderBy(a => a))
        {
            var del = new FluentButton(_t, "", false, Glyph.Delete);
            new ToolTip().SetToolTip(del, "Убрать из исключений");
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
        var p = Page("Проверка");
        p.Controls.Add(Note("Напишите что-нибудь с ошибками и нажмите «Исправить». Используются текущие настройки."));

        var input = new TextBox { Multiline = true, Text = "ghbdtn rfr ltkf? z dxthf yt cvju ghbqnb, ndbnnth gjcvjnhb" };
        var inFrame = new Framed(_t, input, S(600), S(130));
        input.Font = new Font(UiFamily, 11.5f);
        p.Controls.Add(new TextBlock(_t, "Текст с ошибками", Caption, _t.Muted) { Margin = new Padding(S(2), S(4), 0, S(2)) });
        p.Controls.Add(inFrame);

        var go = new FluentButton(_t, "Исправить", true, Glyph.Sparkle);
        var status = new TextBlock(_t, "", Body, _t.Muted);
        var bar = new Panel { Height = S(52), BackColor = _t.Back };
        go.Location = new Point(0, S(10));
        status.SetBounds(go.Width + S(14), S(16), S(600), S(24));
        bar.Controls.Add(go);
        bar.Controls.Add(status);
        p.Controls.Add(bar);

        var output = new TextBox { Multiline = true, ReadOnly = true };
        var outFrame = new Framed(_t, output, S(600), S(130));
        output.Font = new Font(UiFamily, 11.5f);
        p.Controls.Add(new TextBlock(_t, "Результат", Caption, _t.Muted) { Margin = new Padding(S(2), S(4), 0, S(2)) });
        p.Controls.Add(outFrame);

        go.Click += async (_, _) =>
        {
            var text = input.Text.Trim();
            if (text.Length == 0) return;
            status.Text = "Исправляю…";
            status.Color = _t.Muted;
            output.Text = "";
            var sw = Stopwatch.StartNew();
            try
            {
                string result = text, provider = "только раскладка";
                if (_cfg.LocalLayoutFix) result = (await LayoutFixer.CreateAsync(_cfg.Languages)).Fix(result);
                var afterLayout = result;
                if (_cfg.UseAi)
                {
                    try { (result, provider) = await AiClient.CorrectAsync(result, _cfg); }
                    catch (NoProvidersException) { provider = "только раскладка — нет ключа нейросети"; }
                }
                result = Casing.Apply(result, afterLayout, _cfg.Capitalization);
                output.Text = result;
                status.Text = $"✓  {provider} · {sw.Elapsed.TotalSeconds:0.0} с";
                status.Color = _t.Good;
            }
            catch (Exception e)
            {
                status.Text = "✗  " + e.Message;
                status.Color = _t.Bad;
            }
            status.Invalidate();
        };
        return p;
    }

    // ================================================================ About
    private Control BuildAbout()
    {
        var p = Page("О программе");
        var hero = new CardPanel(_t) { Height = S(120) };
        string version = typeof(SettingsForm).Assembly.GetName().Version?.ToString(3) ?? "";
        hero.Paint += (_, e) =>
        {
            var g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            AppIcon.Draw(g, new Rectangle(S(22), S(26), S(68), S(68)), true);
            TextRenderer.DrawText(g, "FixIt", Subtitle, new Point(S(110), S(24)), _t.Text);
            TextRenderer.DrawText(g, "Версия " + version, Caption, new Point(S(111), S(52)), _t.Muted);
            TextRenderer.DrawText(g, "Исправляет раскладку, опечатки и пунктуацию в русском, украинском и английском тексте по горячей клавише.",
                Body, new Rectangle(S(110), S(74), hero.Width - S(130), S(40)), _t.Text, TextFormatFlags.WordBreak);
        };
        p.Controls.Add(hero);

        p.Controls.Add(Header("Приватность"));
        var priv = Card(Glyph.Shield, "Текст уходит в выбранную нейросеть",
            "Google, Groq или OpenRouter получают текст, который вы исправляете. Не исправляйте пароли и секреты. " +
            "Бесплатные тарифы могут использовать запросы для обучения моделей. Исправление раскладки работает локально.", null);
        p.Controls.Add(priv);

        p.Controls.Add(Header("Ссылки"));
        SettingCard Link(string icon, string title, string desc, string url)
        {
            var c = Card(icon, title, desc, null);
            c.Clickable = true;
            c.Cursor = Cursors.Hand;
            c.Click += (_, _) => OpenUrl(url);
            return c;
        }
        var gh = Link(Glyph.Code, "Исходный код", "github.com/fisspariee/fixit", "https://github.com/fisspariee/fixit");
        var cfg = Link(Glyph.Settings, "Открыть config.json", "Все настройки в одном файле рядом с программой", AppConfig.ConfigPath);
        var dir = Link(Glyph.Folder, "Открыть папку программы", "Там же журнал fixit.log (без вашего текста)", AppConfig.AppDir);
        Join(gh, cfg, dir);
        foreach (var c in new[] { gh, cfg, dir }) p.Controls.Add(c);

        p.Controls.Add(Header("Благодарности"));
        p.Controls.Add(Card(Glyph.Heart, "wordfreq", "Частотные словари для исправления раскладки — Robyn Speer, CC BY-SA 4.0", null));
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

    public int HeightFor(int width) => S(68);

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
        if (u.Contains("groq")) return ("Q", Color.FromArgb(245, 80, 54));
        if (u.Contains("openrouter")) return ("OR", Color.FromArgb(124, 92, 255));
        if (u.Contains("deepseek")) return ("D", Color.FromArgb(77, 107, 254));
        return ("AI", Color.FromArgb(120, 120, 120));
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        using (var bg = new SolidBrush(Parent?.BackColor ?? _t.Back)) g.FillRectangle(bg, ClientRectangle);
        int radius = S(6);
        FillRounded(g, _hover ? _t.CardHover : _t.Card, _t.CardBorder, new Rectangle(0, 0, Width, Height + (Expanded ? radius : 0)), radius);

        TextRenderer.DrawText(g, Priority.ToString(), Theme.Caption, new Rectangle(S(8), 0, S(20), Height), _t.Disabled,
            TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);

        var (letter, color) = Avatar();
        var av = new Rectangle(S(32), (Height - S(32)) / 2, S(32), S(32));
        if (!Provider.Enabled) color = Theme.Blend(color, _t.Card, 0.6f);
        using (var b = new SolidBrush(color)) g.FillEllipse(b, av);
        TextRenderer.DrawText(g, letter, letter.Length > 1 ? AvatarFontSmall : AvatarFont, av, Color.White,
            TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);

        int x = S(78);
        var name = string.IsNullOrWhiteSpace(Provider.Name) ? "(без названия)" : Provider.Name;
        TextRenderer.DrawText(g, name, Theme.Body, new Point(x, S(14)), Provider.Enabled ? _t.Text : _t.Disabled);
        var model = string.IsNullOrWhiteSpace(Provider.Model) ? "модель не указана" : Provider.Model;
        TextRenderer.DrawText(g, model, Theme.Caption, new Point(x, S(37)), _t.Muted);

        string chip; Color tint;
        if (!Provider.HasKey) { chip = "Нет ключа"; tint = _t.Warn; }
        else if (LastTest == false) { chip = "Ошибка"; tint = _t.Bad; }
        else if (LastTest == true) { chip = "Работает"; tint = _t.Good; }
        else { chip = "Ключ есть"; tint = _t.Good; }
        var chipSize = TextRenderer.MeasureText(chip, Theme.Caption);
        var chipRect = new Rectangle(_toggle.Left - chipSize.Width - S(40), (Height - S(22)) / 2, chipSize.Width + S(18), S(22));
        FillRounded(g, Theme.Blend(_t.Card, tint, _t.Dark ? 0.22f : 0.12f), Color.Empty, chipRect, S(11));
        TextRenderer.DrawText(g, chip, Theme.Caption, chipRect, tint, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);

        TextRenderer.DrawText(g, Expanded ? Glyph.Up : Glyph.Down, Theme.Icon12, new Rectangle(Width - S(40), 0, S(24), Height), _t.Muted,
            TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
    }
}

/// <summary>The FixIt logo: rounded green square with a white "F" and a small spark.</summary>
internal static class AppIcon
{
    public static void Draw(Graphics g, Rectangle r, bool enabled)
    {
        g.SmoothingMode = SmoothingMode.AntiAlias;
        var c1 = enabled ? Color.FromArgb(52, 199, 89) : Color.FromArgb(150, 150, 150);
        var c2 = enabled ? Color.FromArgb(20, 140, 70) : Color.FromArgb(110, 110, 110);
        using var path = Theme.Rounded(r, r.Width * 0.24f);
        using (var b = new LinearGradientBrush(r, c1, c2, LinearGradientMode.ForwardDiagonal)) g.FillPath(b, path);
        using var font = new Font("Segoe UI", r.Height * 0.56f, FontStyle.Bold, GraphicsUnit.Pixel);
        using var sf = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center };
        g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.AntiAlias;
        g.DrawString("F", font, Brushes.White, new RectangleF(r.X - r.Width * 0.04f, r.Y + r.Height * 0.03f, r.Width, r.Height), sf);
        float s = r.Width * 0.11f, cx = r.Right - r.Width * 0.24f, cy = r.Top + r.Height * 0.26f;
        using var spark = new GraphicsPath();
        spark.AddPolygon(new[]
        {
            new PointF(cx, cy - s * 1.4f), new PointF(cx + s * 0.35f, cy - s * 0.35f), new PointF(cx + s * 1.4f, cy),
            new PointF(cx + s * 0.35f, cy + s * 0.35f), new PointF(cx, cy + s * 1.4f), new PointF(cx - s * 0.35f, cy + s * 0.35f),
            new PointF(cx - s * 1.4f, cy), new PointF(cx - s * 0.35f, cy - s * 0.35f),
        });
        using (var w = new SolidBrush(Color.FromArgb(235, 255, 255, 255))) g.FillPath(w, spark);
    }

    public static Bitmap Render(int size, bool enabled)
    {
        var bmp = new Bitmap(size, size);
        using var g = Graphics.FromImage(bmp);
        Draw(g, new Rectangle(0, 0, size - 1, size - 1), enabled);
        return bmp;
    }
}
