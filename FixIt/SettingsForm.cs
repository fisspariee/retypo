using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Linq;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace FixIt;

/// <summary>The settings window: hotkeys, what to fix, AI providers, excluded apps, a try-it box, about.</summary>
internal sealed class SettingsForm : Form
{
    private readonly AppConfig _cfg; // working copy, written to config.json on Save
    private readonly Theme _t = Theme.Current();
    private readonly Panel _content = new() { Dock = DockStyle.Fill, Padding = new Padding(28, 20, 28, 8) };
    private readonly List<(Button nav, Control page)> _pages = new();

    // General
    private HotkeyBox _hkFix = null!, _hkUndo = null!;
    private CheckBox _layout = null!, _ai = null!, _ru = null!, _uk = null!, _en = null!;
    private CheckBox _selectLine = null!, _restoreClip = null!, _notify = null!, _startup = null!;
    private NumericUpDown _timeout = null!, _totalTimeout = null!;
    private ComboBox _casing = null!;
    private static readonly (string mode, string label)[] CasingModes =
    {
        (Casing.Auto, "Ставить по правилам (Привет, как дела?)"),
        (Casing.Keep, "Не менять — как я написал (привет, как дела?)"),
        (Casing.Lower, "Всё строчными (привет, как дела?)"),
    };

    // Providers
    private CheckedListBox _provList = null!;
    private TextBox _pName = null!, _pUrl = null!, _pKey = null!, _pExtra = null!;
    private ComboBox _pModel = null!;
    private Label _pStatus = null!;
    private LinkLabel _pKeyLink = null!;
    private Panel _pDetails = null!;
    private bool _loadingProvider;

    // Excluded apps
    private ListBox _apps = null!;

    // Try it
    private TextBox _tryIn = null!, _tryOut = null!;
    private Label _tryStatus = null!;

    /// <summary>Show without taking focus (used for screenshots in tests).</summary>
    public bool NoActivate { get; set; }
    protected override bool ShowWithoutActivation => NoActivate;

    public SettingsForm(AppConfig current, int startPage = 0)
    {
        _cfg = JsonSerializer.Deserialize<AppConfig>(JsonSerializer.Serialize(current, AppConfig.Json), AppConfig.Json)!;

        Text = "FixIt — настройки";
        Font = Theme.Body;
        AutoScaleMode = AutoScaleMode.Dpi;
        StartPosition = FormStartPosition.CenterScreen;
        ClientSize = new Size(1040, 680);
        MinimumSize = new Size(960, 620);
        BackColor = _t.Back;
        ForeColor = _t.Text;
        try { Icon = Icon.ExtractAssociatedIcon(Environment.ProcessPath!); } catch { /* no icon */ }

        var nav = BuildNav();
        var bottom = BuildBottomBar();
        Controls.Add(_content);
        Controls.Add(nav);
        Controls.Add(bottom);

        AddPage("⚙  Основное", BuildGeneral());
        AddPage("✦  Нейросети", BuildProviders());
        AddPage("⊘  Исключения", BuildExcluded());
        AddPage("✎  Проверка", BuildTry());
        AddPage("ⓘ  О программе", BuildAbout());

        _t.Apply(this);
        StyleNav();
        ShowPage(startPage);
        HandleCreated += (_, _) => _t.ApplyTitleBar(this);
    }

    // ================================================================ chrome
    private FlowLayoutPanel _navPanel = null!;

    private Control BuildNav()
    {
        var logo = new Label
        {
            Text = "FixIt", Font = new Font("Segoe UI Semibold", 18f), AutoSize = false,
            Height = 64, Dock = DockStyle.Top, TextAlign = ContentAlignment.MiddleLeft, Padding = new Padding(20, 0, 0, 0),
        };
        _navPanel = new FlowLayoutPanel
        {
            Dock = DockStyle.Fill, FlowDirection = FlowDirection.TopDown, WrapContents = false,
            Padding = new Padding(8, 4, 8, 0),
        };
        var panel = new Panel { Dock = DockStyle.Left, Width = 200, BackColor = _t.Nav };
        panel.Controls.Add(_navPanel);
        panel.Controls.Add(logo);
        logo.ForeColor = _t.Accent;
        return panel;
    }

    private Control BuildBottomBar()
    {
        var save = new Button { Text = "Сохранить", Tag = "primary", Size = new Size(130, 36), Font = Theme.Bold };
        var cancel = new Button { Text = "Отмена", Size = new Size(110, 36) };
        save.Click += (_, _) => Save();
        cancel.Click += (_, _) => { DialogResult = DialogResult.Cancel; Close(); };
        CancelButton = cancel;
        var flow = new FlowLayoutPanel
        {
            Dock = DockStyle.Right, FlowDirection = FlowDirection.RightToLeft, Width = 300, WrapContents = false,
            Padding = new Padding(0, 10, 20, 0),
        };
        flow.Controls.Add(save);
        flow.Controls.Add(cancel);
        var bar = new Panel { Dock = DockStyle.Bottom, Height = 58, BackColor = _t.Back };
        var line = new Panel { Dock = DockStyle.Top, Height = 1, BackColor = _t.Border };
        bar.Controls.Add(flow);
        bar.Controls.Add(line);
        return bar;
    }

    private void AddPage(string title, Control page)
    {
        var b = new Button
        {
            Text = title, Tag = "nav", Width = 182, Height = 40, TextAlign = ContentAlignment.MiddleLeft,
            FlatStyle = FlatStyle.Flat, Font = Theme.NavFont, Padding = new Padding(10, 0, 0, 0), Margin = new Padding(0, 2, 0, 2),
            Cursor = Cursors.Hand,
        };
        b.FlatAppearance.BorderSize = 0;
        int index = _pages.Count;
        b.Click += (_, _) => ShowPage(index);
        _navPanel.Controls.Add(b);
        page.Dock = DockStyle.Fill;
        page.Visible = false;
        _content.Controls.Add(page);
        _pages.Add((b, page));
    }

    private int _current = -1;

    public void ShowPage(int index)
    {
        if (index < 0 || index >= _pages.Count) index = 0;
        _current = index;
        for (int i = 0; i < _pages.Count; i++) _pages[i].page.Visible = i == index;
        StyleNav();
    }

    public int PageCount => _pages.Count;

    private void StyleNav()
    {
        for (int i = 0; i < _pages.Count; i++)
        {
            var b = _pages[i].nav;
            bool on = i == _current;
            b.BackColor = on ? _t.NavHover : _t.Nav;
            b.ForeColor = on ? _t.Text : _t.Muted;
            b.FlatAppearance.MouseOverBackColor = _t.NavHover;
            b.FlatAppearance.MouseDownBackColor = _t.NavHover;
            b.Font = on ? new Font("Segoe UI Semibold", 10.5f) : Theme.NavFont;
        }
    }

    // ================================================================ helpers
    private static FlowLayoutPanel Column() => new()
    {
        FlowDirection = FlowDirection.TopDown, WrapContents = false, AutoScroll = true,
    };

    private static Label Title(string text) => new()
    {
        Text = text, Font = Theme.Title, AutoSize = true, Margin = new Padding(0, 0, 0, 4),
    };

    private static Label Muted(string text, int width = 600) => new()
    {
        Text = text, Tag = "muted", Font = Theme.Small, AutoSize = true, MaximumSize = new Size(width, 0),
        Margin = new Padding(0, 0, 0, 10),
    };

    private static Label Section(string text) => new()
    {
        Text = text, Font = Theme.Section, AutoSize = true, Margin = new Padding(0, 16, 0, 6),
    };

    private static CheckBox Check(string text, bool value) => new()
    {
        Text = text, Checked = value, AutoSize = true, Margin = new Padding(2, 3, 0, 3), Cursor = Cursors.Hand,
    };

    private static TableLayoutPanel Grid(int labelWidth = 170)
    {
        var g = new TableLayoutPanel { AutoSize = true, ColumnCount = 2, Margin = new Padding(0, 0, 0, 0) };
        g.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, labelWidth));
        g.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        return g;
    }

    private static void Row(TableLayoutPanel g, string label, Control c)
    {
        var l = new Label { Text = label, AutoSize = true, Anchor = AnchorStyles.Left, Margin = new Padding(0, 6, 8, 6) };
        c.Margin = new Padding(0, 4, 0, 4);
        g.Controls.Add(l);
        g.Controls.Add(c);
    }

    private static void OpenUrl(string url)
    {
        try { Process.Start(new ProcessStartInfo(url) { UseShellExecute = true }); } catch { /* ignore */ }
    }

    // ================================================================ General
    private Control BuildGeneral()
    {
        var col = Column();
        col.Controls.Add(Title("Основное"));
        col.Controls.Add(Muted("Выделите текст (или просто допишите строку) и нажмите горячую клавишу — текст исправится прямо на месте."));

        col.Controls.Add(Section("Горячие клавиши"));
        var g = Grid();
        _hkFix = new HotkeyBox { Width = 220, Value = _cfg.HotkeyFix };
        _hkUndo = new HotkeyBox { Width = 220, Value = _cfg.HotkeyUndo };
        Row(g, "Исправить текст", _hkFix);
        Row(g, "Вернуть как было", _hkUndo);
        col.Controls.Add(g);
        col.Controls.Add(Muted("Кликните в поле и нажмите новое сочетание. Работает в любой раскладке."));

        col.Controls.Add(Section("Что исправлять"));
        _layout = Check("Неправильную раскладку (ghbdtn → привет) — локально, без интернета", _cfg.LocalLayoutFix);
        _ai = Check("Опечатки, запятые, точки и заглавные буквы — через нейросеть", _cfg.UseAi);
        col.Controls.Add(_layout);
        col.Controls.Add(_ai);

        var caseRow = new FlowLayoutPanel { AutoSize = true, WrapContents = false, Margin = new Padding(0, 6, 0, 0) };
        caseRow.Controls.Add(new Label { Text = "Заглавные буквы:", AutoSize = true, Margin = new Padding(0, 5, 10, 0) });
        _casing = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = 400 };
        foreach (var (_, label) in CasingModes) _casing.Items.Add(label);
        _casing.SelectedIndex = Math.Max(0, Array.FindIndex(CasingModes, m => m.mode == Casing.Normalize(_cfg.Capitalization)));
        caseRow.Controls.Add(_casing);
        col.Controls.Add(caseRow);

        var langs = new FlowLayoutPanel { AutoSize = true, WrapContents = false, Margin = new Padding(0, 6, 0, 0) };
        langs.Controls.Add(new Label { Text = "Языки:", AutoSize = true, Margin = new Padding(0, 5, 10, 0) });
        _ru = Check("Русский", _cfg.Languages.Contains("ru"));
        _uk = Check("Українська", _cfg.Languages.Contains("uk"));
        _en = Check("English", _cfg.Languages.Contains("en"));
        foreach (var c in new[] { _ru, _uk, _en }) { c.Margin = new Padding(0, 3, 16, 0); langs.Controls.Add(c); }
        col.Controls.Add(langs);

        col.Controls.Add(Section("Поведение"));
        _selectLine = Check("Если ничего не выделено — брать строку до курсора", _cfg.SelectLineIfNothingSelected);
        _restoreClip = Check("Возвращать прежнее содержимое буфера обмена", _cfg.RestoreClipboard);
        _notify = Check("Показывать уведомление «Исправлено ✓»", _cfg.NotifySuccess);
        _startup = Check("Запускать вместе с Windows", Startup.IsEnabled);
        foreach (var c in new[] { _selectLine, _restoreClip, _notify, _startup }) col.Controls.Add(c);

        var t = Grid();
        _timeout = new NumericUpDown { Minimum = 1, Maximum = 60, DecimalPlaces = 0, Width = 70, Value = (decimal)Math.Clamp(_cfg.TimeoutSec, 1, 60) };
        _totalTimeout = new NumericUpDown { Minimum = 2, Maximum = 120, DecimalPlaces = 0, Width = 70, Value = (decimal)Math.Clamp(_cfg.TotalTimeoutSec, 2, 120) };
        Row(t, "Ждать одну нейросеть", WithSuffix(_timeout, "сек"));
        Row(t, "Ждать все по очереди", WithSuffix(_totalTimeout, "сек"));
        t.Margin = new Padding(0, 10, 0, 0);
        col.Controls.Add(t);
        return col;
    }

    private static Control WithSuffix(Control c, string suffix)
    {
        var f = new FlowLayoutPanel { AutoSize = true, WrapContents = false, Margin = new Padding(0) };
        c.Margin = new Padding(0);
        f.Controls.Add(c);
        f.Controls.Add(new Label { Text = suffix, Tag = "muted", AutoSize = true, Margin = new Padding(6, 4, 0, 0) });
        return f;
    }

    // ================================================================ Providers
    private static readonly (string label, ProviderConfig p, string keyUrl)[] Presets =
    {
        ("Google Gemini (бесплатно)", new ProviderConfig { Name = "Gemini Flash-Lite",
            BaseUrl = "https://generativelanguage.googleapis.com/v1beta/openai/", Model = "gemini-3.1-flash-lite" },
            "https://aistudio.google.com/apikey"),
        ("Groq (бесплатно)", new ProviderConfig { Name = "Groq gpt-oss-120b", BaseUrl = "https://api.groq.com/openai/v1",
            Model = "openai/gpt-oss-120b", ExtraBody = new JsonObject { ["reasoning_effort"] = "low" } },
            "https://console.groq.com/keys"),
        ("OpenRouter (бесплатные модели)", new ProviderConfig { Name = "OpenRouter Gemma 4 (free)",
            BaseUrl = "https://openrouter.ai/api/v1", Model = "google/gemma-4-31b-it:free" },
            "https://openrouter.ai/settings/keys"),
        ("Другой (OpenAI-совместимый)", new ProviderConfig { Name = "Мой провайдер", BaseUrl = "https://", Model = "" }, ""),
    };

    private static string KeyUrlFor(string baseUrl) =>
        baseUrl.Contains("googleapis") ? "https://aistudio.google.com/apikey"
        : baseUrl.Contains("groq") ? "https://console.groq.com/keys"
        : baseUrl.Contains("openrouter") ? "https://openrouter.ai/settings/keys"
        : baseUrl.Contains("deepseek") ? "https://platform.deepseek.com/api_keys"
        : "";

    private Control BuildProviders()
    {
        var root = new TableLayoutPanel { ColumnCount = 1, RowCount = 3 };
        root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        root.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        root.Controls.Add(Title("Нейросети"));
        root.Controls.Add(Muted("Пробуются сверху вниз: если первая не ответила или упёрлась в лимит, берётся следующая. " +
                                "Галочка — включена. Ключи хранятся только в config.json рядом с программой.", 640));

        var body = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, Margin = new Padding(0, 6, 0, 0) };
        body.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 270));
        body.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));

        // left: list + buttons
        var left = new Panel { Dock = DockStyle.Fill, Margin = new Padding(0, 0, 16, 0) };
        _provList = new CheckedListBox
        {
            Dock = DockStyle.Fill, IntegralHeight = false, CheckOnClick = false, Font = Theme.Body,
        };
        foreach (var p in _cfg.Providers) _provList.Items.Add(ProvLabel(p), p.Enabled);
        _provList.SelectedIndexChanged += (_, _) => LoadProvider();
        _provList.ItemCheck += (_, e) => { if (e.Index >= 0 && e.Index < _cfg.Providers.Count) _cfg.Providers[e.Index].Enabled = e.NewValue == CheckState.Checked; };

        var btns = new FlowLayoutPanel { Dock = DockStyle.Bottom, AutoSize = true, Padding = new Padding(0, 6, 0, 0) };
        var up = SmallButton("↑", "Выше (важнее)");
        var down = SmallButton("↓", "Ниже");
        var add = new Button { Text = "+ Добавить", AutoSize = true, Height = 32, Margin = new Padding(0, 0, 6, 0) };
        var del = SmallButton("✕", "Удалить");
        up.Click += (_, _) => MoveProvider(-1);
        down.Click += (_, _) => MoveProvider(+1);
        del.Click += (_, _) => RemoveProvider();
        var addMenu = new ContextMenuStrip();
        foreach (var (label, preset, _) in Presets)
            addMenu.Items.Add(label, null, (_, _) => AddProvider(preset));
        add.Click += (_, _) => addMenu.Show(add, new Point(0, add.Height));
        btns.Controls.AddRange(new Control[] { add, up, down, del });
        left.Controls.Add(_provList);
        left.Controls.Add(btns);

        // right: details
        _pDetails = new Panel { Dock = DockStyle.Fill, AutoScroll = true };
        var col = new FlowLayoutPanel { FlowDirection = FlowDirection.TopDown, WrapContents = false, AutoSize = true, Dock = DockStyle.Top };
        var g = Grid(110);
        _pName = new TextBox { Width = 380 };
        _pUrl = new TextBox { Width = 380 };
        _pModel = new ComboBox { Width = 284, DropDownStyle = ComboBoxStyle.DropDown };
        var loadModels = new Button { Text = "Список", Width = 84, Height = 30, Margin = new Padding(6, 0, 0, 0) };
        loadModels.Click += async (_, _) => await LoadModelsAsync();
        var modelRow = new FlowLayoutPanel { AutoSize = true, WrapContents = false, Margin = new Padding(0) };
        modelRow.Controls.Add(_pModel);
        modelRow.Controls.Add(loadModels);
        _pKey = new TextBox { Width = 284, UseSystemPasswordChar = true };
        var eye = new Button { Text = "Показать", Width = 90, Height = 30, Margin = new Padding(6, 0, 0, 0) };
        eye.Click += (_, _) => { _pKey.UseSystemPasswordChar = !_pKey.UseSystemPasswordChar; eye.Text = _pKey.UseSystemPasswordChar ? "Показать" : "Скрыть"; };
        var keyRow = new FlowLayoutPanel { AutoSize = true, WrapContents = false, Margin = new Padding(0) };
        keyRow.Controls.Add(_pKey);
        keyRow.Controls.Add(eye);
        _pExtra = new TextBox { Width = 380 };
        Row(g, "Название", _pName);
        Row(g, "Адрес API", _pUrl);
        Row(g, "Модель", modelRow);
        Row(g, "API-ключ", keyRow);
        Row(g, "Доп. параметры", _pExtra);
        col.Controls.Add(g);

        _pKeyLink = new LinkLabel { AutoSize = true, Text = "Получить бесплатный ключ →", Margin = new Padding(110, 2, 0, 0) };
        _pKeyLink.LinkClicked += (_, _) => { var u = KeyUrlFor(_pUrl.Text); if (u != "") OpenUrl(u); };
        col.Controls.Add(_pKeyLink);
        col.Controls.Add(Muted("«Доп. параметры» — JSON, который добавляется к запросу, например {\"reasoning_effort\": \"low\"}. Можно оставить пустым.", 500));

        var test = new Button { Text = "Проверить", Tag = "primary", Width = 130, Height = 34, Margin = new Padding(110, 6, 0, 0), Font = Theme.Bold };
        test.Click += async (_, _) => await TestProviderAsync();
        col.Controls.Add(test);
        _pStatus = new Label { Tag = "status", AutoSize = true, MaximumSize = new Size(500, 0), Margin = new Padding(110, 8, 0, 0) };
        col.Controls.Add(_pStatus);
        _pDetails.Controls.Add(col);

        foreach (var tb in new Control[] { _pName, _pUrl, _pModel, _pKey, _pExtra })
            tb.TextChanged += (_, _) => StoreProvider();

        body.Controls.Add(left, 0, 0);
        body.Controls.Add(_pDetails, 1, 0);
        root.Controls.Add(body);
        body.Dock = DockStyle.Fill;

        if (_cfg.Providers.Count > 0) _provList.SelectedIndex = 0;
        else _pDetails.Enabled = false;
        return root;
    }

    private static Button SmallButton(string text, string tip)
    {
        var b = new Button { Text = text, Width = 38, Height = 32, Margin = new Padding(0, 0, 6, 0) };
        new ToolTip().SetToolTip(b, tip);
        return b;
    }

    private static string ProvLabel(ProviderConfig p) =>
        (string.IsNullOrWhiteSpace(p.Name) ? p.Model : p.Name) + (p.HasKey ? "" : "   (нет ключа)");

    private ProviderConfig? SelectedProvider =>
        _provList.SelectedIndex >= 0 && _provList.SelectedIndex < _cfg.Providers.Count ? _cfg.Providers[_provList.SelectedIndex] : null;

    private void LoadProvider()
    {
        var p = SelectedProvider;
        _pDetails.Enabled = p != null;
        if (p == null) return;
        _loadingProvider = true;
        _pName.Text = p.Name;
        _pUrl.Text = p.BaseUrl;
        _pModel.Text = p.Model;
        _pKey.Text = p.HasKey ? p.ApiKey : "";
        _pKey.PlaceholderText = "вставьте ключ сюда";
        _pExtra.Text = p.ExtraBody is { Count: > 0 } ? p.ExtraBody.ToJsonString() : "";
        _pKeyLink.Visible = KeyUrlFor(p.BaseUrl) != "";
        _pStatus.Text = "";
        _loadingProvider = false;
    }

    private void StoreProvider()
    {
        if (_loadingProvider) return;
        var p = SelectedProvider;
        if (p == null) return;
        p.Name = _pName.Text.Trim();
        p.BaseUrl = _pUrl.Text.Trim();
        p.Model = _pModel.Text.Trim();
        p.ApiKey = _pKey.Text.Trim();
        _pKeyLink.Visible = KeyUrlFor(p.BaseUrl) != "";
        try
        {
            p.ExtraBody = string.IsNullOrWhiteSpace(_pExtra.Text) ? new JsonObject() : JsonNode.Parse(_pExtra.Text)?.AsObject();
            _pExtra.ForeColor = _t.Text;
        }
        catch
        {
            _pExtra.ForeColor = _t.Bad; // invalid JSON: keep the old value
        }
        int i = _provList.SelectedIndex;
        var label = ProvLabel(p);
        if ((string)_provList.Items[i] != label) _provList.Items[i] = label;
    }

    private void AddProvider(ProviderConfig preset)
    {
        var p = new ProviderConfig
        {
            Name = preset.Name, BaseUrl = preset.BaseUrl, Model = preset.Model, Enabled = true,
            ExtraBody = preset.ExtraBody?.DeepClone().AsObject() ?? new JsonObject(),
        };
        _cfg.Providers.Add(p);
        _provList.Items.Add(ProvLabel(p), true);
        _provList.SelectedIndex = _provList.Items.Count - 1;
        _pKey.Focus();
    }

    private void RemoveProvider()
    {
        int i = _provList.SelectedIndex;
        if (i < 0) return;
        var p = _cfg.Providers[i];
        if (MessageBox.Show(this, $"Удалить «{p.Name}»?", "FixIt", MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes) return;
        _cfg.Providers.RemoveAt(i);
        _provList.Items.RemoveAt(i);
        if (_provList.Items.Count > 0) _provList.SelectedIndex = Math.Min(i, _provList.Items.Count - 1);
        else _pDetails.Enabled = false;
    }

    private void MoveProvider(int delta)
    {
        int i = _provList.SelectedIndex, j = i + delta;
        if (i < 0 || j < 0 || j >= _cfg.Providers.Count) return;
        (_cfg.Providers[i], _cfg.Providers[j]) = (_cfg.Providers[j], _cfg.Providers[i]);
        _loadingProvider = true;
        for (int k = 0; k < _cfg.Providers.Count; k++)
        {
            _provList.Items[k] = ProvLabel(_cfg.Providers[k]);
            _provList.SetItemChecked(k, _cfg.Providers[k].Enabled);
        }
        _loadingProvider = false;
        _provList.SelectedIndex = j;
    }

    private void SetStatus(Label l, string text, bool? good)
    {
        l.Text = text;
        l.ForeColor = good == null ? _t.Muted : good.Value ? _t.Good : _t.Bad;
    }

    private async Task TestProviderAsync()
    {
        var p = SelectedProvider;
        if (p == null) return;
        if (!p.HasKey) { SetStatus(_pStatus, "Сначала вставьте API-ключ.", false); return; }
        SetStatus(_pStatus, "Проверяю…", null);
        var one = new AppConfig
        {
            Languages = CurrentLanguages(), TimeoutSec = 20, TotalTimeoutSec = 20,
            Providers = new() { new ProviderConfig { Name = p.Name, BaseUrl = p.BaseUrl, Model = p.Model, ApiKey = p.ApiKey, ExtraBody = p.ExtraBody, Enabled = true } },
        };
        var sw = Stopwatch.StartNew();
        try
        {
            var (text, _) = await AiClient.CorrectAsync("ghbdtn rfr ltkf? z dxthf yt cvju ghbqnb", one);
            SetStatus(_pStatus, $"✓ Работает, {sw.Elapsed.TotalSeconds:0.0} с\n«{text}»", true);
        }
        catch (Exception e)
        {
            SetStatus(_pStatus, "✗ " + e.Message, false);
        }
    }

    private async Task LoadModelsAsync()
    {
        var p = SelectedProvider;
        if (p == null) return;
        if (!p.HasKey) { SetStatus(_pStatus, "Для списка моделей нужен API-ключ.", false); return; }
        SetStatus(_pStatus, "Загружаю список моделей…", null);
        try
        {
            using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(15) };
            using var req = new HttpRequestMessage(HttpMethod.Get, p.BaseUrl.TrimEnd('/') + "/models");
            req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", p.ResolveKey());
            using var resp = await http.SendAsync(req);
            var json = await resp.Content.ReadAsStringAsync();
            resp.EnsureSuccessStatusCode();
            using var doc = JsonDocument.Parse(json);
            var ids = doc.RootElement.GetProperty("data").EnumerateArray()
                .Select(m => m.GetProperty("id").GetString() ?? "")
                .Select(id => id.StartsWith("models/") ? id[7..] : id)
                .Where(id => id.Length > 0 && !id.Contains("tts") && !id.Contains("whisper") && !id.Contains("embedding")
                             && !id.Contains("image") && !id.Contains("audio") && !id.Contains("guard"))
                .OrderBy(id => id).ToList();
            var current = _pModel.Text;
            _pModel.Items.Clear();
            foreach (var id in ids) _pModel.Items.Add(id);
            _pModel.Text = current;
            _pModel.DroppedDown = true;
            SetStatus(_pStatus, $"Моделей: {ids.Count}. Выберите в списке.", null);
        }
        catch (Exception e)
        {
            SetStatus(_pStatus, "✗ Не удалось получить список: " + e.Message, false);
        }
    }

    // ================================================================ Excluded apps
    private Control BuildExcluded()
    {
        var root = new TableLayoutPanel { ColumnCount = 1, RowCount = 4 };
        root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        root.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        root.Controls.Add(Title("Исключения"));
        root.Controls.Add(Muted("В этих программах горячая клавиша ничего не делает: игры, терминалы, менеджеры паролей. " +
                                "Поля для паролей пропускаются везде автоматически.", 640));

        _apps = new ListBox { Dock = DockStyle.Fill, IntegralHeight = false, Font = Theme.Body, Margin = new Padding(0, 6, 0, 0), Width = 420 };
        foreach (var a in _cfg.ExcludedApps.OrderBy(a => a)) _apps.Items.Add(a);
        var listHost = new Panel { Dock = DockStyle.Fill, Width = 440 };
        listHost.Controls.Add(_apps);
        _apps.Dock = DockStyle.Left;
        root.Controls.Add(listHost);

        var bar = new FlowLayoutPanel { AutoSize = true, Margin = new Padding(0, 8, 0, 0) };
        var running = new ComboBox { Width = 260, DropDownStyle = ComboBoxStyle.DropDown };
        running.DropDown += (_, _) =>
        {
            if (running.Items.Count > 0) return;
            var names = Process.GetProcesses()
                .Where(pr => { try { return pr.MainWindowHandle != IntPtr.Zero; } catch { return false; } })
                .Select(pr => pr.ProcessName.ToLowerInvariant() + ".exe")
                .Where(n => n != "fixit.exe").Distinct().OrderBy(n => n);
            foreach (var n in names) running.Items.Add(n);
        };
        var add = new Button { Text = "Добавить", Width = 100, Height = 32, Margin = new Padding(8, 0, 0, 0) };
        var del = new Button { Text = "Удалить выбранную", AutoSize = true, Height = 32, Margin = new Padding(8, 0, 0, 0) };
        add.Click += (_, _) =>
        {
            var n = running.Text.Trim().ToLowerInvariant();
            if (n.Length == 0) return;
            if (!n.EndsWith(".exe")) n += ".exe";
            if (!_apps.Items.Contains(n)) _apps.Items.Add(n);
            running.Text = "";
        };
        del.Click += (_, _) => { if (_apps.SelectedIndex >= 0) _apps.Items.RemoveAt(_apps.SelectedIndex); };
        bar.Controls.AddRange(new Control[] { running, add, del });
        root.Controls.Add(bar);
        return root;
    }

    // ================================================================ Try it
    private Control BuildTry()
    {
        var root = new TableLayoutPanel { ColumnCount = 1, RowCount = 6 };
        root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        root.RowStyles.Add(new RowStyle(SizeType.Percent, 50));
        root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        root.RowStyles.Add(new RowStyle(SizeType.Percent, 50));
        root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        root.Controls.Add(Title("Проверка"));
        root.Controls.Add(Muted("Напишите что-нибудь с ошибками и нажмите «Исправить» — используются текущие настройки, даже несохранённые."));

        _tryIn = new TextBox { Multiline = true, Dock = DockStyle.Fill, ScrollBars = ScrollBars.Vertical, Font = new Font("Segoe UI", 11f),
                               Text = "ghbdtn rfr ltkf? z dxthf yt cvju ghbqnb, ndbnnth gjcvjnhb" };
        root.Controls.Add(_tryIn);

        var bar = new FlowLayoutPanel { AutoSize = true, Margin = new Padding(0, 8, 0, 8) };
        var go = new Button { Text = "Исправить ↓", Tag = "primary", Width = 140, Height = 34, Font = Theme.Bold };
        go.Click += async (_, _) => await TryAsync();
        _tryStatus = new Label { Tag = "status", AutoSize = true, Margin = new Padding(12, 8, 0, 0) };
        bar.Controls.Add(go);
        bar.Controls.Add(_tryStatus);
        root.Controls.Add(bar);

        _tryOut = new TextBox { Multiline = true, Dock = DockStyle.Fill, ReadOnly = true, ScrollBars = ScrollBars.Vertical, Font = new Font("Segoe UI", 11f) };
        root.Controls.Add(_tryOut);
        return root;
    }

    private async Task TryAsync()
    {
        var text = _tryIn.Text.Trim();
        if (text.Length == 0) return;
        ApplyGeneral();
        SetStatus(_tryStatus, "Исправляю…", null);
        _tryOut.Text = "";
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
            _tryOut.Text = result;
            SetStatus(_tryStatus, $"✓ {provider}, {sw.Elapsed.TotalSeconds:0.0} с", true);
        }
        catch (Exception e)
        {
            SetStatus(_tryStatus, "✗ " + e.Message, false);
        }
    }

    // ================================================================ About
    private Control BuildAbout()
    {
        var col = Column();
        col.Controls.Add(Title("FixIt " + (typeof(SettingsForm).Assembly.GetName().Version?.ToString(3) ?? "")));
        col.Controls.Add(Muted("Исправляет раскладку, опечатки и пунктуацию в русском, украинском и английском тексте по горячей клавише."));

        col.Controls.Add(Section("⚠ Приватность"));
        col.Controls.Add(Muted("Исправляемый текст отправляется в выбранную нейросеть (Google, Groq, OpenRouter…). " +
                               "Не исправляйте пароли и секреты. Бесплатные тарифы могут использовать запросы для обучения моделей. " +
                               "Исправление раскладки работает локально и ничего никуда не отправляет.", 620));

        col.Controls.Add(Section("Ссылки"));
        void Link(string text, Action a)
        {
            var l = new LinkLabel { Text = text, AutoSize = true, Margin = new Padding(0, 3, 0, 3) };
            l.LinkClicked += (_, _) => a();
            col.Controls.Add(l);
        }
        Link("Исходный код на GitHub", () => OpenUrl("https://github.com/fisspariee/fixit"));
        Link("Открыть config.json", () => OpenUrl(AppConfig.ConfigPath));
        Link("Открыть папку программы (там же fixit.log)", () => OpenUrl(AppConfig.AppDir));

        col.Controls.Add(Section("Благодарности"));
        col.Controls.Add(Muted("Частотные словари — wordfreq (Robyn Speer), CC BY-SA 4.0.", 620));
        return col;
    }

    // ================================================================ save
    private List<string> CurrentLanguages()
    {
        var l = new List<string>();
        if (_ru.Checked) l.Add("ru");
        if (_uk.Checked) l.Add("uk");
        if (_en.Checked) l.Add("en");
        return l;
    }

    private void ApplyGeneral()
    {
        _cfg.HotkeyFix = _hkFix.Value;
        _cfg.HotkeyUndo = _hkUndo.Value;
        _cfg.LocalLayoutFix = _layout.Checked;
        _cfg.UseAi = _ai.Checked;
        _cfg.Capitalization = CasingModes[Math.Max(0, _casing.SelectedIndex)].mode;
        _cfg.Languages = CurrentLanguages();
        _cfg.SelectLineIfNothingSelected = _selectLine.Checked;
        _cfg.RestoreClipboard = _restoreClip.Checked;
        _cfg.NotifySuccess = _notify.Checked;
        _cfg.TimeoutSec = (double)_timeout.Value;
        _cfg.TotalTimeoutSec = Math.Max((double)_totalTimeout.Value, _cfg.TimeoutSec);
        _cfg.ExcludedApps = _apps.Items.Cast<string>().ToList();
    }

    private void Save()
    {
        ApplyGeneral();
        string? err = null;
        try { Hotkey.Parse(_cfg.HotkeyFix); Hotkey.Parse(_cfg.HotkeyUndo); }
        catch (FormatException e) { err = e.Message; }
        if (err == null && string.Equals(_cfg.HotkeyFix, _cfg.HotkeyUndo, StringComparison.OrdinalIgnoreCase))
            err = "Горячие клавиши «исправить» и «вернуть» должны отличаться.";
        if (err == null && _cfg.Languages.Count == 0) err = "Выберите хотя бы один язык.";
        if (err != null)
        {
            ShowPage(0);
            MessageBox.Show(this, err, "FixIt", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return;
        }
        try
        {
            _cfg.Save();
            if (_startup.Checked != Startup.IsEnabled) Startup.Set(_startup.Checked);
        }
        catch (Exception e)
        {
            MessageBox.Show(this, "Не удалось сохранить: " + e.Message, "FixIt", MessageBoxButtons.OK, MessageBoxIcon.Error);
            return;
        }
        Saved = _cfg;
        DialogResult = DialogResult.OK;
        Close();
    }

    /// <summary>The saved config, or null if the window was cancelled.</summary>
    public AppConfig? Saved { get; private set; }
}
