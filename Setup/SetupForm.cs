using Retypo;
using System;
using System.ComponentModel;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using Retypo.Updates;
using static RetypoSetup.Th;

namespace RetypoSetup;

/// <summary>
/// The installer window, in the same style as Retypo's settings: white sidebar with the steps,
/// grey content area with white rounded cards and black pill buttons. Also used for uninstall and updates.
/// </summary>
internal sealed class SetupForm : Form
{
    public enum Mode { Install, ElevatedInstall, Uninstall, Update }

    private readonly Mode _mode;
    private readonly Th T = Th.Current;
    private readonly InstallOptions _o;
    private readonly string[] _steps;
    private readonly Panel[] _pages;
    private readonly Panel _sidebar = new Panel();
    private readonly TextLabel _title = new TextLabel("", Th.Title) { Wrap = false };
    private readonly TextLabel _subtitle = new TextLabel("", Th.Body);
    private readonly Pill _next = new Pill(L.T("Далее"), true), _back = new Pill(L.T("Назад")), _cancel = new Pill(L.T("Отмена"));
    private readonly CancellationTokenSource _cts = new CancellationTokenSource();
    private readonly InstalledInfo? _installed = Sys.FindInstalled();
    private int _page;
    private bool _busy, _failed;
    private string? _error;
    private ReleaseManifest? _release;
    private readonly bool _runtimeInstalled = DotNet.IsInstalled();

    // uninstall / update arguments
    public string UninstallDir = "";
    public Scope UninstallScope = Scope.Machine;
    public string UpdateDir = "";
    public int UpdatePid;
    public bool SelfDeleteOnExit;

    /// <summary>Exit code for the elevated copy: 0 = installed, 2 = installed and "run" ticked, 1 = failed.</summary>
    public int ResultCode { get; private set; } = 1;
    /// <summary>Set when the user picked another language: Program opens the wizard again in it.</summary>
    public string? RestartLanguage { get; private set; }
    private readonly Pill[] _langPills = new Pill[3];

    private int W => ClientSize.Width - S(250) - S(80); // content width
    private int X0 => S(250) + S(40);

    public SetupForm(Mode mode, InstallOptions? options = null, string? lang = null)
    {
        _mode = mode;
        _o = options ?? new InstallOptions();
        if (lang != null) _o.Lang = lang;
        if (mode == Mode.Install && _installed != null)
        {
            _o.Scope = _installed.Scope;
            _o.Dir = _installed.Dir;
        }
        _steps = mode switch
        {
            Mode.Uninstall => new[] { "Подтверждение", "Удаление", "Готово" },
            Mode.Update => new[] { "Обновление", "Готово" },
            _ => new[] { "Приветствие", "Соглашение", "Папка", "Параметры", "Установка", "Готово" },
        };

        Text = mode switch { Mode.Uninstall => L.T("Удаление Retypo"), Mode.Update => L.T("Обновление Retypo"), _ => L.T("Установка Retypo") };
        AutoScaleMode = AutoScaleMode.None;
        FormBorderStyle = FormBorderStyle.FixedSingle;
        MaximizeBox = false;
        StartPosition = FormStartPosition.CenterScreen;
        ClientSize = new Size(S(920), S(620));
        BackColor = T.Back;
        ForeColor = T.Text;
        Font = Th.Body;
        try { Icon = Icon.ExtractAssociatedIcon(Process.GetCurrentProcess().MainModule!.FileName); } catch { }

        _sidebar.SetBounds(0, 0, S(250), ClientSize.Height);
        _sidebar.BackColor = T.Sidebar;
        _sidebar.Paint += PaintSidebar;
        EnableDoubleBuffer(_sidebar);
        Controls.Add(_sidebar);
        if (mode == Mode.Install)
        {
            // Language of the installer and of Retypo itself: picked on the first page.
            var langs = new[] { (L.Ru, "RU"), (L.Uk, "UA"), (L.En, "EN") };
            int lx = S(24);
            for (int i = 0; i < langs.Length; i++)
            {
                var (code, label) = langs[i];
                var pill = new Pill(label) { Segment = true, Selected = L.Lang == code, Height = S(30) };
                pill.Width = S(62);
                pill.Location = new Point(lx, ClientSize.Height - S(116));
                lx += pill.Width + S(6);
                pill.Click += (_, _) =>
                {
                    if (code == L.Lang) return;
                    RestartLanguage = code;
                    Close();
                };
                _langPills[i] = pill;
                _sidebar.Controls.Add(pill);
            }
        }

        _title.SetBounds(X0, S(30), W, S(44));
        _subtitle.SetBounds(X0, S(76), W, S(40));
        _subtitle.Color = T.Muted;
        Controls.Add(_title);
        Controls.Add(_subtitle);

        int by = ClientSize.Height - S(66);
        foreach (var b in new[] { _cancel, _back, _next }) Controls.Add(b);
        _next.Click += (_, _) => Next();
        _back.Click += (_, _) => Go(_page - 1);
        _cancel.Click += (_, _) => CancelClicked();
        _next.Top = _back.Top = _cancel.Top = by;

        _pages = mode switch
        {
            Mode.Uninstall => new[] { UninstallConfirmPage(), ProgressPage(Engine.UninstallSteps), DonePage() },
            Mode.Update => new[] { ProgressPage(Engine.UpdateSteps), DonePage() },
            _ => new[] { WelcomePage(), LicensePage(), FolderPage(), OptionsPage(), ProgressPage(Engine.InstallSteps), DonePage() },
        };
        foreach (var p in _pages)
        {
            p.SetBounds(X0, S(124), W, ClientSize.Height - S(124) - S(86));
            p.Visible = false;
            Controls.Add(p);
        }

        HandleCreated += (_, _) => T.ApplyChrome(this);
        Shown += (_, _) => OnShownAsync();
        FormClosing += OnClosing;
        Go(mode == Mode.ElevatedInstall ? 4 : 0);
    }

    private static void EnableDoubleBuffer(Control c) =>
        typeof(Control).GetProperty("DoubleBuffered", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!.SetValue(c, true, null);

    // ================================================================ navigation
    private void Go(int page)
    {
        if (page < 0 || page >= _pages.Length) return;
        _page = page;
        for (int i = 0; i < _pages.Length; i++) _pages[i].Visible = i == page;
        _sidebar.Invalidate();
        foreach (var lp in _langPills) if (lp != null) lp.Visible = page == 0;
        UpdateTexts();
        UpdateButtons();
    }

    private bool IsProgressPage => _steps[_page] is "Установка" or "Удаление" or "Обновление";
    private bool IsDonePage => _page == _pages.Length - 1;

    private void UpdateTexts()
    {
        var name = _steps[_page];
        (string t, string s) = (_mode, name) switch
        {
            (_, "Приветствие") => (_installed != null ? L.T("Обновление Retypo") : L.T("Установка Retypo"),
                                   L.T("Retypo исправляет неправильную раскладку, опечатки и пунктуацию по горячей клавише.")),
            (_, "Соглашение") => (L.T("Лицензионное соглашение"), L.T("Прочитайте условия использования программы.")),
            (_, "Папка") => (L.T("Куда установить"), L.T("Для всех пользователей — надёжнее; только для себя — без прав администратора.")),
            (_, "Параметры") => (L.T("Параметры"), L.T("Это можно изменить позже в настройках Retypo.")),
            (Mode.Update, "Обновление") => (L.T("Обновляю Retypo"), L.T("Это займёт несколько секунд, настройки и ключи сохранятся.")),
            (_, "Установка") => (L.T("Устанавливаю"), L.T("Скачиваю и проверяю файлы. Не закрывайте окно.")),
            (_, "Подтверждение") => (L.T("Удаление Retypo"), L.T("Программа будет удалена с этого компьютера.")),
            (_, "Удаление") => (L.T("Удаляю"), L.T("Это займёт пару секунд.")),
            _ => ("", ""),
        };
        if (IsDonePage)
        {
            t = _failed ? L.T("Что-то пошло не так") : _mode switch { Mode.Uninstall => L.T("Retypo удалён"), Mode.Update => L.T("Готово"), _ => L.T("Готово") };
            s = "";
        }
        _title.Text = t;
        _subtitle.Text = s;
    }

    private void UpdateButtons()
    {
        if (_pages == null) return; // still building the pages
        int right = ClientSize.Width - S(40), gap = S(10);
        _back.Visible = _mode is Mode.Install && _page > 0 && !IsProgressPage && !IsDonePage;
        _cancel.Visible = !IsDonePage;
        _cancel.Enabled = !_busy || (_mode is Mode.Install or Mode.ElevatedInstall);
        _next.Visible = !IsProgressPage;
        _next.Glyph = null;
        _next.Text = _steps[_page] switch
        {
            "Параметры" => L.T("Установить"),
            "Подтверждение" => L.T("Удалить"),
            _ => IsDonePage ? (_failed && _mode != Mode.Uninstall ? L.T("Повторить") : L.T("Готово")) : L.T("Далее"),
        };
        if (_steps[_page] == "Параметры" && NeedsElevation()) _next.Glyph = Th.GShield;
        _next.Enabled = CanGoNext();
        _next.FitWidth();
        _cancel.Text = IsProgressPage ? L.T("Отмена") : (_failed ? L.T("Закрыть") : L.T("Отмена"));
        _cancel.FitWidth();

        int x = right;
        if (_next.Visible) { _next.Left = x - _next.Width; x = _next.Left - gap; }
        if (_back.Visible) { _back.Left = x - _back.Width; x = _back.Left - gap; }
        if (_cancel.Visible) { _cancel.Left = x - _cancel.Width; }
        if (IsDonePage && _failed && _mode != Mode.Uninstall) { _cancel.Visible = true; _cancel.Text = L.T("Закрыть"); _cancel.FitWidth(); _cancel.Left = _next.Left - gap - _cancel.Width; }
    }

    private bool CanGoNext() => _steps[_page] switch
    {
        "Приветствие" => _release != null,
        "Соглашение" => _accept?.Checked == true,
        "Папка" => _dirError == null,
        _ => true,
    };

    private bool NeedsElevation() => _o.Scope == Scope.Machine && !Sys.IsAdmin();

    private void Next()
    {
        if (IsDonePage)
        {
            if (_failed && _mode is Mode.Install or Mode.ElevatedInstall) { _failed = false; Go(4); _ = RunInstallAsync(); return; }
            Finish();
            return;
        }
        if (!CanGoNext()) return;
        switch (_steps[_page])
        {
            case "Параметры":
                if (NeedsElevation()) { _ = InstallElevatedAsync(); return; }
                Go(_page + 1);
                _ = RunInstallAsync();
                return;
            case "Подтверждение":
                Go(1);
                _ = RunUninstallAsync();
                return;
        }
        Go(_page + 1);
    }

    private void CancelClicked()
    {
        if (_busy) { _cts.Cancel(); _cancel.Enabled = false; return; }
        Close();
    }

    private void OnClosing(object? sender, FormClosingEventArgs e)
    {
        if (_busy && e.CloseReason == CloseReason.UserClosing)
        {
            if (_mode is Mode.Install or Mode.ElevatedInstall && _progressStep < 3) _cts.Cancel();
            e.Cancel = true; // finish or roll back first
        }
    }

    private void Finish()
    {
        if (!_failed)
        {
            bool run = _runCheck?.Checked == true;
            switch (_mode)
            {
                case Mode.Install:
                    if (run) Sys.StartAsUser(Path.Combine(_o.Dir, ReleaseManifest.AppExe));
                    ResultCode = 0;
                    break;
                case Mode.ElevatedInstall:
                    ResultCode = run ? 2 : 0; // the non-elevated installer starts Retypo as the real user
                    break;
                default:
                    ResultCode = 0;
                    break;
            }
        }
        Close();
    }

    /// <summary>For screenshots: show a page with sample state, without touching the network or the disk.</summary>
    public bool Demo { get; set; }
    protected override bool ShowWithoutActivation => Demo;

    internal void ShowDemo(int page, bool failed = false)
    {
        Demo = true;
        // The installer's own version, so screenshots for the README never show an old number.
        var av = typeof(SetupForm).Assembly.GetName().Version ?? new Version(0, 0, 0);
        var demoVersion = new Version(av.Major, av.Minor, Math.Max(0, av.Build));
        _release = new ReleaseManifest { Version = demoVersion };
        FillWelcomeIfAny();
        if (_accept != null) _accept.Checked = page > 1;
        if (IsProgressIndex(page))
        {
            Go(page);
            for (int i = 0; i < _stepList.Height / S(44); i++)
                _stepList.Set(i, i < 2 ? StepList.State.Done : i == 2 ? StepList.State.Running : StepList.State.Waiting,
                    i == 0 ? L.F("версия {0}, подпись разработчика верна", demoVersion.ToString(3)) : i == 1 ? L.T("уже установлен") : i == 2 ? L.T("2,6 МБ из 4,1 МБ") : null);
            if (_mode == Mode.Install) _stepList.Set(1, StepList.State.Skipped, L.T("уже установлен"));
            _bar.Value = 62;
            _busy = true;
            UpdateButtons();
            return;
        }
        if (page == _pages.Length - 1)
        {
            _failed = failed;
            _doneText = failed
                ? L.T("Установка не завершена: нет связи с сервером.\r\n\r\nНичего важного не изменено. Можно попробовать ещё раз. Подробности — в журнале установки.")
                : _mode == Mode.Uninstall
                    ? L.T("Retypo удалён с этого компьютера. Ваши настройки остались в ") + Sys.UserDataDir + L.T(" — при повторной установке всё вернётся.\r\n\r\nСпасибо, что пользовались!")
                    : L.F("Retypo {0} установлен в {1}.\r\n\r\n", demoVersion.ToString(3), _o.Dir) + L.T("Значок появится в трее возле часов. Нажмите Ctrl+Alt+F в любом поле: Retypo исправит весь текст, выделять ничего не нужно. ") +
                      L.T("При первом запуске Retypo сам откроет настройки, чтобы вы добавили бесплатный ключ нейросети.");
            ShowDone();
            return;
        }
        Go(page);
    }

    private bool IsProgressIndex(int page) => _steps[page] is "Установка" or "Удаление" or "Обновление";
    private void FillWelcomeIfAny() { if (_mode == Mode.Install) { FillWelcome(); _hero.Invalidate(); } }

    private async void OnShownAsync()
    {
        if (Demo) return;
        switch (_mode)
        {
            case Mode.Install: await LoadReleaseAsync(); break;
            case Mode.ElevatedInstall: await RunInstallAsync(); break;
            case Mode.Update: await RunUpdateAsync(); break;
        }
    }

    // ================================================================ sidebar
    private void PaintSidebar(object? sender, PaintEventArgs e)
    {
        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.ClearTypeGridFit;
        Retypo.AppIcon.Draw(g, new Rectangle(S(22), S(26), S(36), S(36)), true);
        TextRenderer.DrawText(g, "Retypo", Th.Logo, new Point(S(66), S(20)), T.Text);
        TextRenderer.DrawText(g, _mode switch { Mode.Uninstall => L.T("Удаление"), Mode.Update => L.T("Обновление"), _ => L.T("Установщик") },
            Th.Caption, new Point(S(68), S(52)), T.Muted);

        int y = S(110), row = S(46);
        for (int i = 0; i < _steps.Length; i++)
        {
            var r = new Rectangle(S(14), y + i * row, S(222), S(40));
            bool current = i == _page, done = i < _page && !(_failed && i == _page);
            if (current) Th.Fill(g, r, S(20), T.NavSelected);
            int c = S(26);
            var circle = new Rectangle(r.X + S(10), r.Y + (r.Height - c) / 2, c, c);
            Color fill = done ? T.Accent : current ? (_failed && IsDonePage ? T.Bad : T.Accent) : T.Input;
            using (var b = new SolidBrush(fill)) g.FillEllipse(b, circle);
            if (done) TextRenderer.DrawText(g, Th.GCheck, Th.IconSmall, circle, T.OnAccent, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
            else TextRenderer.DrawText(g, (i + 1).ToString(), Th.Caption, circle, current ? T.OnAccent : T.Muted, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
            TextRenderer.DrawText(g, L.T(_steps[i]), current ? Th.BodyStrong : Th.Nav, new Rectangle(circle.Right + S(12), r.Y, r.Width - c - S(30), r.Height),
                current || done ? T.Text : T.Muted, TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix);
        }

        var ver = typeof(SetupForm).Assembly.GetName().Version;
        TextRenderer.DrawText(g, L.F("Установщик {0}", ver?.ToString(3)), Th.Caption, new Point(S(24), _sidebar.Height - S(52)), T.Muted);
        TextRenderer.DrawText(g, "github.com/" + ReleaseManifest.Repo.Split('/')[0], Th.Caption, new Point(S(24), _sidebar.Height - S(32)), T.Muted);
    }

    // ================================================================ pages
    private Panel NewPage() => new Panel { BackColor = T.Back };

    // ---------------------------------------------------------------- welcome
    private InfoList _welcomeInfo = null!;
    private Pill _retry = null!;
    private CardBox _hero = null!;

    private Panel WelcomePage()
    {
        var p = NewPage();
        _hero = new CardBox { Ink = true, Radius = S(22) };
        _hero.SetBounds(0, 0, W, S(150));
        _hero.Paint += (_, e) =>
        {
            var g = e.Graphics;
            Retypo.AppIcon.Draw(g, new Rectangle(S(28), S(35), S(80), S(80)), true);
            TextRenderer.DrawText(g, "Retypo", Th.Big, new Point(S(128), S(36)), T.InkText);
            TextRenderer.DrawText(g, L.T("ghbdtn → привет · опечатки · запятые"), Th.Body, new Point(S(131), S(82)), T.InkMuted);
            string badge = _release != null ? L.T("Версия ") + _release.Version.ToString(3) : _error != null ? L.T("Нет связи") : L.T("Проверяю версию…");
            var size = TextRenderer.MeasureText(badge, Th.Caption);
            var br = new Rectangle(_hero.Width - size.Width - S(52), S(28), size.Width + S(26), S(30));
            Th.Fill(g, br, br.Height / 2f, T.Pill);
            TextRenderer.DrawText(g, badge, Th.Caption, br, Color.White, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
        };
        p.Controls.Add(_hero);

        _welcomeInfo = new InfoList();
        _welcomeInfo.SetBounds(0, S(166), W, S(220));
        p.Controls.Add(_welcomeInfo);
        FillWelcome();

        _retry = new Pill(L.T("Повторить")) { Glyph = Th.GRefresh, Visible = false };
        _retry.FitWidth();
        _retry.Location = new Point(W - _retry.Width - S(20), S(166) + S(220) - _retry.Height - S(18));
        _retry.Click += async (_, _) => { _retry.Visible = false; await LoadReleaseAsync(); };
        p.Controls.Add(_retry);
        _retry.BringToFront();
        return p;
    }

    private void FillWelcome()
    {
        _welcomeInfo.Rows.Clear();
        if (_installed != null)
            _welcomeInfo.Rows.Add((Th.GRefresh, L.F("Retypo {0} уже установлен", _installed.Version), L.T("Обновлю его до последней версии. Настройки и ключи сохранятся")));
        _welcomeInfo.Rows.Add((Th.GDownload, L.T("Скачаю последнюю версию с GitHub"),
            _error != null ? L.T("Не удалось: ") + _error : L.T("Около 4 МБ. Файлы подписаны разработчиком, подпись проверяется перед установкой")));
        _welcomeInfo.Rows.Add((Th.GCheck, ".NET 10 Desktop Runtime",
            _runtimeInstalled ? L.T("Уже установлен на этом компьютере") : L.T("Нужен для работы Retypo. Скачаю с сайта Microsoft (около 55 МБ) и проверю подпись")));
        if (_installed == null)
            _welcomeInfo.Rows.Add((Th.GLock, L.T("Без рекламы и телеметрии"), L.T("Текст уходит только в нейросеть, которую вы выберете в настройках")));
        _welcomeInfo.ErrorRow = _error != null ? (_installed != null ? 1 : 0) : -1;
        _welcomeInfo.Invalidate();
    }

    private async Task LoadReleaseAsync()
    {
        _error = null;
        FillWelcome();
        _hero.Invalidate();
        try
        {
            _release = await Task.Run(() => Net.LatestReleaseAsync(_cts.Token));
            Log.Write("latest release " + _release.Version.ToString(3));
        }
        catch (Exception e)
        {
            Log.Write("release check failed: " + e);
            _error = Engine.Friendly(e);
            _retry.Visible = true;
        }
        FillWelcome();
        _hero.Invalidate();
        UpdateButtons();
    }

    // ---------------------------------------------------------------- license
    private CheckRow? _accept;

    private Panel LicensePage()
    {
        var p = NewPage();
        var card = new CardBox();
        card.SetBounds(0, 0, W, S(330));
        var box = new TextBox
        {
            Multiline = true, ReadOnly = true, BorderStyle = BorderStyle.None, ScrollBars = ScrollBars.Vertical,
            BackColor = T.Card, ForeColor = T.Text, Font = Th.Body, TabStop = false,
            Text = ReadLicense(),
        };
        box.SetBounds(S(22), S(18), W - S(30), S(330) - S(36));
        T.ThemeScrollBars(box);
        card.Controls.Add(box);
        p.Controls.Add(card);

        _accept = new CheckRow(L.T("Я принимаю условия лицензионного соглашения"), false);
        _accept.SetBounds(S(4), S(346), W - S(8), S(34));
        _accept.CheckedChanged += (_, _) => UpdateButtons();
        p.Controls.Add(_accept);
        return p;
    }

    private static string ReadLicense()
    {
        var asm = typeof(SetupForm).Assembly;
        using (var s = asm.GetManifestResourceStream(L.Lang == L.Ru ? "License.txt" : $"License.{L.Lang}.txt") ?? asm.GetManifestResourceStream("License.txt"))
        using (var r = new StreamReader(s!, System.Text.Encoding.UTF8))
            return r.ReadToEnd().Replace("\r\n", "\n").Replace("\n", "\r\n");
    }

    // ---------------------------------------------------------------- folder
    private ChoiceCard _machine = null!, _user = null!;
    private Field _dirField = null!;
    private TextLabel _dirNote = null!;
    private string? _dirError;

    private Panel FolderPage()
    {
        var p = NewPage();
        _machine = new ChoiceCard(Th.GShield, L.T("Для всех пользователей"), L.T("Program Files. Нужны права администратора, зато программу никто не подменит"));
        _user = new ChoiceCard(Th.GPerson, L.T("Только для меня"), L.T("Папка в вашем профиле. Без прав администратора, обновления ставятся тихо"));
        _machine.SetBounds(0, 0, W, S(76));
        _user.SetBounds(0, S(86), W, S(76));
        _machine.IsSelected = _o.Scope == Scope.Machine;
        _user.IsSelected = _o.Scope == Scope.User;
        void Pick(Scope s)
        {
            bool wasDefault = string.Equals(_o.Dir.TrimEnd('\\'), Sys.DefaultDir(_o.Scope), StringComparison.OrdinalIgnoreCase);
            _o.Scope = s;
            _machine.IsSelected = s == Scope.Machine;
            _user.IsSelected = s == Scope.User;
            if (wasDefault) _dirField.Box.Text = Sys.DefaultDir(s);
            CheckFolder();
        }
        _machine.Selected += (_, _) => Pick(Scope.Machine);
        _user.Selected += (_, _) => Pick(Scope.User);
        p.Controls.Add(_machine);
        p.Controls.Add(_user);

        var card = new CardBox();
        card.SetBounds(0, S(178), W, S(150));
        var label = new TextLabel(L.T("Папка установки"), Th.BodyStrong);
        label.SetBounds(S(22), S(18), W - S(44), S(24));
        _dirField = new Field();
        var browse = new Pill(L.T("Обзор…"));
        _dirField.SetBounds(S(22), S(50), W - S(44) - browse.Width - S(10), S(40));
        browse.Location = new Point(W - S(22) - browse.Width, S(51));
        _dirField.Box.Text = _o.Dir;
        _dirField.Box.TextChanged += (_, _) => { _o.Dir = _dirField.Box.Text.Trim(); CheckFolder(); };
        browse.Click += (_, _) => Browse();
        _dirNote = new TextLabel("", Th.Caption, T.Muted);
        _dirNote.SetBounds(S(24), S(100), W - S(48), S(40));
        card.Controls.Add(label);
        card.Controls.Add(_dirField);
        card.Controls.Add(browse);
        card.Controls.Add(_dirNote);
        p.Controls.Add(card);
        CheckFolder();
        return p;
    }

    private void Browse()
    {
        using (var d = new FolderBrowserDialog { Description = L.T("Выберите папку для Retypo"), ShowNewFolderButton = true })
        {
            try { d.SelectedPath = Directory.Exists(_o.Dir) ? _o.Dir : Path.GetDirectoryName(_o.Dir) ?? ""; } catch { }
            if (d.ShowDialog(this) != DialogResult.OK) return;
            var path = d.SelectedPath;
            // Picking "C:\Tools" means "C:\Tools\Retypo", like other installers do.
            if (!string.Equals(Path.GetFileName(path.TrimEnd('\\')), "Retypo", StringComparison.OrdinalIgnoreCase)) path = Path.Combine(path, "Retypo");
            _dirField.Box.Text = path;
        }
    }

    private void CheckFolder()
    {
        if (_dirNote == null) return;
        _dirError = Sys.CheckDir(_o.Dir);
        if (_dirError == null && _o.Scope == Scope.User && !Sys.IsUnderUserProfile(_o.Dir) && !CanWriteSomewhere(_o.Dir))
            _dirError = L.T("Для установки «только для меня» выберите папку, куда можно писать без прав администратора");
        if (_dirError != null)
        {
            _dirNote.Text = _dirError;
            _dirNote.Color = T.Bad;
        }
        else
        {
            long free = Sys.FreeSpace(_o.Dir);
            string need = _runtimeInstalled ? L.T("Нужно около 5 МБ") : L.T("Нужно около 5 МБ и ещё 200 МБ для .NET");
            string drive = Path.GetPathRoot(_o.Dir)?.TrimEnd('\\') ?? "";
            _dirNote.Text = need + (free > 0 ? L.F(". Свободно на диске {0} {1}", drive, FormatGb(free)) : "") +
                            (_installed != null && string.Equals(_installed.Dir, _o.Dir.TrimEnd('\\'), StringComparison.OrdinalIgnoreCase) ? L.T(". Retypo уже установлен здесь") : "");
            _dirNote.Color = T.Muted;
        }
        _dirNote.Invalidate();
        UpdateButtons();
    }

    private static string FormatGb(long b) => b > 1L << 30 ? (b / (double)(1L << 30)).ToString("0") + L.T(" ГБ") : Sys.Mb(b);

    private static bool CanWriteSomewhere(string dir)
    {
        try
        {
            var d = new DirectoryInfo(dir);
            while (d != null && !d.Exists) d = d.Parent;
            if (d == null) return false;
            var probe = Path.Combine(d.FullName, ".retypo-" + Guid.NewGuid().ToString("N"));
            File.WriteAllText(probe, "");
            File.Delete(probe);
            return true;
        }
        catch { return false; }
    }

    // ---------------------------------------------------------------- options
    private TextLabel _updateNote = null!;

    private Panel OptionsPage()
    {
        var p = NewPage();
        var card = new CardBox();
        card.SetBounds(0, 0, W, S(160));
        var desktop = new CheckRow(L.T("Ярлык на рабочем столе"), _o.Desktop);
        var autostart = new CheckRow(L.T("Запускать вместе с Windows"), _o.Autostart, L.T("Retypo тихо сидит в трее и ждёт горячую клавишу Ctrl+Alt+F"));
        desktop.SetBounds(S(22), S(20), W - S(44), S(34));
        autostart.SetBounds(S(22), S(70), W - S(44), S(56));
        desktop.CheckedChanged += (_, _) => _o.Desktop = desktop.Checked;
        autostart.CheckedChanged += (_, _) => _o.Autostart = autostart.Checked;
        card.Controls.Add(desktop);
        card.Controls.Add(autostart);
        p.Controls.Add(card);

        var upd = new CardBox();
        upd.SetBounds(0, S(176), W, S(150));
        var head = new TextLabel(L.T("Обновления"), Th.BodyStrong);
        head.SetBounds(S(22), S(18), W, S(24));
        upd.Controls.Add(head);
        var modes = new[] { ("auto", L.T("Автоматически")), ("ask", L.T("Спрашивать")), ("off", L.T("Не проверять")) };
        var pills = new Pill[modes.Length];
        int x = S(22);
        for (int i = 0; i < modes.Length; i++)
        {
            var (key, label) = modes[i];
            var pill = new Pill(label) { Segment = true, Selected = _o.UpdateMode == key };
            pill.Location = new Point(x, S(54));
            x += pill.Width + S(8);
            pill.Click += (_, _) =>
            {
                _o.UpdateMode = key;
                foreach (var q in pills) { q.Selected = q == pill; q.Invalidate(); }
                UpdateModeNote();
            };
            pills[i] = pill;
            upd.Controls.Add(pill);
        }
        _updateNote = new TextLabel("", Th.Caption, T.Muted);
        _updateNote.SetBounds(S(24), S(104), W - S(48), S(40));
        upd.Controls.Add(_updateNote);
        p.Controls.Add(upd);
        UpdateModeNote();
        return p;
    }

    private void UpdateModeNote()
    {
        _updateNote.Text = _o.UpdateMode switch
        {
            "auto" => _o.Scope == Scope.User
                ? L.T("Новые версии скачиваются и ставятся сами, Retypo просто перезапустится.")
                : L.T("Новые версии скачиваются сами; установка — в одно нажатие (Windows спросит права администратора)."),
            "off" => L.T("Retypo не будет обращаться к GitHub. Проверить можно вручную в настройках."),
            _ => L.T("Retypo покажет уведомление о новой версии, а вы решите, когда обновиться."),
        };
        _updateNote.Invalidate();
    }

    // ---------------------------------------------------------------- progress
    private StepList _stepList = null!;
    private ProgressPill _bar = null!;
    private int _progressStep;

    private Panel ProgressPage(string[] steps)
    {
        var p = NewPage();
        var card = new CardBox();
        int h = S(44) * steps.Length + S(90);
        card.SetBounds(0, 0, W, h);
        _stepList = new StepList(steps);
        _stepList.SetBounds(S(24), S(20), W - S(48), S(44) * steps.Length);
        _bar = new ProgressPill();
        _bar.SetBounds(S(24), h - S(40), W - S(48), S(8));
        card.Controls.Add(_stepList);
        card.Controls.Add(_bar);
        p.Controls.Add(card);
        return p;
    }

    private Engine MakeEngine()
    {
        var e = new Engine();
        e.Step = (i, s, note) => BeginInvoke(new Action(() =>
        {
            if (s == StepList.State.Running) _progressStep = i;
            _stepList.Set(i, s, note);
            if (s == StepList.State.Running && note == null) _bar.Value = Math.Max(_bar.Value, i * 100 / Math.Max(1, _stepList.Height / S(44)));
            UpdateButtons();
        }));
        e.Percent = pct => BeginInvoke(new Action(() => _bar.Value = pct));
        return e;
    }

    private async Task RunInstallAsync()
    {
        _busy = true;
        _failed = false;
        for (int i = 0; i < Engine.InstallSteps.Length; i++) _stepList.Set(i, StepList.State.Waiting);
        _bar.Value = 0;
        UpdateButtons();
        var engine = MakeEngine();
        try
        {
            await Task.Run(() => engine.InstallAsync(_o, _mode == Mode.Install, _cts.Token));
            _doneText = L.F("Retypo {0} установлен в {1}.\r\n\r\n", engine.InstalledVersion, _o.Dir) +
                        L.T("Значок появится в трее возле часов. Нажмите Ctrl+Alt+F в любом поле: Retypo исправит весь текст, выделять ничего не нужно. ") +
                        L.T("При первом запуске Retypo сам откроет настройки, чтобы вы добавили бесплатный ключ нейросети.");
        }
        catch (Exception e)
        {
            _failed = true;
            _doneText = (e is OperationCanceledException && _cts.IsCancellationRequested ? L.T("Установка отменена.") : L.T("Установка не завершена: ") + Engine.Friendly(e) + ".") +
                        L.T("\r\n\r\nНичего важного не изменено. Можно попробовать ещё раз. Подробности — в журнале установки.");
        }
        _busy = false;
        ShowDone();
    }

    private async Task InstallElevatedAsync()
    {
        // Program Files needs admin rights: run an elevated copy for the machine-wide part, then do the
        // per-user part (autostart, starting Retypo) here, as the real user.
        var self = Process.GetCurrentProcess().MainModule!.FileName;
        var psi = new ProcessStartInfo(self, $"--elevated-install {_o.ToArgs()} --x {Left} --y {Top}") { UseShellExecute = true, Verb = "runas" };
        Process child;
        try { child = Process.Start(psi)!; }
        catch (Win32Exception e) when (e.NativeErrorCode == 1223)
        {
            MessageBox.Show(this, L.T("Для установки в Program Files нужны права администратора.\r\n\r\nМожно выбрать «Только для меня» — тогда права не нужны."),
                "Retypo", MessageBoxButtons.OK, MessageBoxIcon.Information);
            return;
        }
        Hide();
        int code = await Task.Run(() => { child.WaitForExit(); return child.ExitCode; });
        Log.Write("elevated installer exit code " + code);
        if (code == 0 || code == 2)
        {
            Engine.ApplyUserChoices(_o);
            if (code == 2) Sys.StartAsUser(Path.Combine(_o.Dir, ReleaseManifest.AppExe));
            ResultCode = 0;
        }
        Close();
    }

    private async Task RunUninstallAsync()
    {
        _busy = true;
        UpdateButtons();
        try
        {
            await MakeEngine().UninstallAsync(UninstallDir, UninstallScope, _removeData?.Checked == true);
            _doneText = L.T("Retypo удалён с этого компьютера.") + (_removeData?.Checked == true ? L.T(" Настройки и ключи тоже удалены.") :
                L.T(" Ваши настройки остались в ") + Sys.UserDataDir + L.T(" — при повторной установке всё вернётся.")) + L.T("\r\n\r\nСпасибо, что пользовались!");
        }
        catch (Exception e)
        {
            _failed = true;
            _doneText = L.T("Удаление не завершено: ") + Engine.Friendly(e) + ".";
        }
        _busy = false;
        ShowDone();
    }

    private async Task RunUpdateAsync()
    {
        _busy = true;
        UpdateButtons();
        var engine = MakeEngine();
        try
        {
            await engine.ApplyUpdateAsync(UpdateDir, UpdatePid);
            _doneText = L.F("Retypo обновлён до версии {0} и снова работает в трее.", engine.InstalledVersion);
            _busy = false;
            ShowDone();
            var t = new System.Windows.Forms.Timer { Interval = 2500 };
            t.Tick += (_, _) => { t.Stop(); ResultCode = 0; Close(); };
            t.Start();
            return;
        }
        catch (Exception e)
        {
            _failed = true;
            _doneText = L.T("Обновление не установлено: ") + Engine.Friendly(e) + L.T(". Retypo продолжает работать в прежней версии.");
        }
        _busy = false;
        ShowDone();
    }

    // ---------------------------------------------------------------- done
    private string _doneText = "";
    private CheckRow? _runCheck;
    private TextLabel _doneLabel = null!;
    private Pill _logButton = null!;
    private Panel _doneIcon = null!;

    private Panel DonePage()
    {
        var p = NewPage();
        var card = new CardBox();
        card.SetBounds(0, 0, W, S(330));
        _doneIcon = new Panel { BackColor = T.Card };
        _doneIcon.SetBounds(S(26), S(28), S(64), S(64));
        _doneIcon.Paint += (_, e) =>
        {
            var g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            var r = new Rectangle(0, 0, S(63), S(63));
            using (var b = new SolidBrush(_failed ? T.Bad : T.Accent)) g.FillEllipse(b, r);
            TextRenderer.DrawText(g, _failed ? "\uE711" : Th.GCheck, Th.IconBig, r, _failed ? Color.White : T.OnAccent,
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
        };
        EnableDoubleBuffer(_doneIcon);
        card.Controls.Add(_doneIcon);

        _doneLabel = new TextLabel("", Th.Body);
        _doneLabel.SetBounds(S(110), S(30), W - S(140), S(180));
        card.Controls.Add(_doneLabel);

        if (_mode is Mode.Install or Mode.ElevatedInstall)
        {
            _runCheck = new CheckRow(L.T("Запустить Retypo"), true);
            _runCheck.SetBounds(S(110), S(240), W - S(140), S(34));
            card.Controls.Add(_runCheck);
        }
        _logButton = new Pill(L.T("Открыть журнал")) { Visible = false };
        _logButton.Location = new Point(S(110), S(250));
        _logButton.Click += (_, _) => { try { Process.Start(new ProcessStartInfo("notepad.exe", $"\"{Log.Path}\"")); } catch { } };
        card.Controls.Add(_logButton);
        p.Controls.Add(card);
        return p;
    }

    private void ShowDone()
    {
        Go(_pages.Length - 1);
        _doneLabel.Text = _doneText;
        _doneLabel.FitHeight(W - S(140));
        _doneLabel.Invalidate();
        int below = Math.Max(_doneLabel.Bottom, S(92)) + S(20);
        if (_runCheck != null) _runCheck.Top = below;
        _logButton.Top = below;
        _doneIcon.Invalidate();
        if (_runCheck != null) _runCheck.Visible = !_failed;
        _logButton.Visible = _failed;
        UpdateTexts();
        UpdateButtons();
        Activate();
    }

    // ---------------------------------------------------------------- uninstall confirm
    private CheckRow? _removeData;

    private Panel UninstallConfirmPage()
    {
        var p = NewPage();
        var card = new CardBox();
        card.SetBounds(0, 0, W, S(250));
        var icon = new Panel { BackColor = T.Card };
        icon.SetBounds(S(26), S(28), S(64), S(64));
        icon.Paint += (_, e) => Retypo.AppIcon.Draw(e.Graphics, new Rectangle(0, 0, S(64), S(64)), true);
        card.Controls.Add(icon);
        var ver = _installed?.Version is { Length: > 0 } v ? " " + v : "";
        var text = new TextLabel(L.F("Удалить Retypo{0}?", ver), Th.Subtitle);
        text.SetBounds(S(110), S(30), W - S(140), S(30));
        var dir = new TextLabel(UninstallDirText(), Th.Caption, T.Muted);
        dir.SetBounds(S(110), S(64), W - S(140), S(36));
        card.Controls.Add(text);
        card.Controls.Add(dir);
        _removeData = new CheckRow(L.T("Удалить также мои настройки, ключи нейросетей и статистику"), false,
            L.T("Папка ") + Sys.UserDataDir + L.T(". Если оставить, при повторной установке всё вернётся"));
        _removeData.SetBounds(S(110), S(130), W - S(140), S(70));
        card.Controls.Add(_removeData);
        p.Controls.Add(card);
        return p;
    }

    private string UninstallDirText() => L.T("Папка: ") + (UninstallDir.Length > 0 ? UninstallDir : _installed?.Dir ?? "");

    protected override void OnLoad(EventArgs e)
    {
        base.OnLoad(e);
        if (_mode == Mode.Uninstall) foreach (Control c in _pages[0].Controls) foreach (Control l in c.Controls)
            if (l is TextLabel t && t.Text.StartsWith(L.T("Папка: "), StringComparison.Ordinal)) t.Text = UninstallDirText();
    }

    protected override void OnFormClosed(FormClosedEventArgs e)
    {
        base.OnFormClosed(e);
        if (SelfDeleteOnExit) ScheduleSelfDelete();
    }

    /// <summary>The temporary uninstaller copy removes itself a few seconds after it exits.</summary>
    public static void ScheduleSelfDelete()
    {
        try
        {
            var self = Process.GetCurrentProcess().MainModule!.FileName;
            var dir = Path.GetDirectoryName(self)!;
            Process.Start(new ProcessStartInfo("cmd.exe", $"/c ping 127.0.0.1 -n 4 > nul & rd /s /q \"{dir}\"")
                { CreateNoWindow = true, UseShellExecute = false, WindowStyle = ProcessWindowStyle.Hidden });
        }
        catch { /* leftover in %TEMP% */ }
    }
}

/// <summary>A white card with a list of icon + title + description rows.</summary>
internal sealed class InfoList : CardBox
{
    public readonly System.Collections.Generic.List<(string glyph, string title, string desc)> Rows = new System.Collections.Generic.List<(string, string, string)>();
    public int ErrorRow = -1;

    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e);
        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        int y = S(18), row = S(64);
        for (int i = 0; i < Rows.Count; i++)
        {
            var (glyph, title, desc) = Rows[i];
            var c = new Rectangle(S(22), y + S(6), S(38), S(38));
            using (var b = new SolidBrush(i == ErrorRow ? T.Bad : T.Input)) g.FillEllipse(b, c);
            TextRenderer.DrawText(g, i == ErrorRow ? Th.GError : glyph, Th.Icon, c, i == ErrorRow ? Color.White : T.Text,
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
            TextRenderer.DrawText(g, title, Th.BodyStrong, new Point(S(76), y + S(4)), T.Text, TextFormatFlags.NoPrefix);
            TextRenderer.DrawText(g, desc, Th.Caption, new Rectangle(S(76), y + S(28), Width - S(96) - (i == ErrorRow ? S(130) : 0), S(34)),
                i == ErrorRow ? T.Bad : T.Muted, TextFormatFlags.NoPrefix | TextFormatFlags.WordBreak | TextFormatFlags.EndEllipsis);
            y += row;
        }
    }
}
