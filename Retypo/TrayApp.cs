using System;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Text;
using System.Linq;
using System.Windows.Forms;

namespace Retypo;

/// <summary>Tray icon, menu and global hotkeys.</summary>
internal sealed class TrayApp : ApplicationContext
{
    private const int IdFix = 1, IdUndo = 2;

    private readonly NotifyIcon _tray;
    private readonly HotkeyWindow _hotkeys = new();
    private readonly Fixer _fixer;
    private readonly ToolStripMenuItem _enabledItem;
    private readonly Icon _iconOn = MakeIcon(true), _iconOff = MakeIcon(false);
    private SettingsForm? _settings;
    private AutoSwitch _auto = null!;
    private readonly Updater _updater;
    private readonly Timer _updateTimer = new();
    private Action? _balloonClick;
    private string? _announced; // update version already announced in a notification
    private readonly System.Collections.Generic.List<System.Threading.RegisteredWaitHandle> _waits = new();

    public TrayApp()
    {
        AppConfig cfg;
        string? configError = null;
        try { cfg = AppConfig.Load(); }
        catch (Exception e)
        {
            // Keep a copy of the broken file first: the defaults saved later must not wipe the user's keys.
            var copy = AppConfig.BackUpBroken();
            cfg = new AppConfig();
            configError = e.Message + (copy != null ? L.F(" (копия сохранена: {0})", System.IO.Path.GetFileName(copy)) : "");
        }
        string? updatedTo = configError == null ? ApplyStartupChanges(cfg) : null;
        L.Set(cfg.UiLanguage);
        Updater.CleanUp();
        RefreshNotificationIcon();

        _fixer = new Fixer(cfg, Notify);

        _enabledItem = new ToolStripMenuItem(L.T("Включено"), null, (_, _) => ToggleEnabled()) { Checked = true, Tag = "Включено" };
        var menu = new ContextMenuStrip { Font = Theme.Body, Renderer = new FluentMenuRenderer(Theme.Current()), Padding = new Padding(0, 4, 0, 4) };
        menu.Opening += (_, _) =>
        {
            menu.Renderer = new FluentMenuRenderer(Theme.Current()); // follow light/dark changes
            foreach (ToolStripItem item in menu.Items) if (item.Tag is string ru) item.Text = L.T(ru); // and the language
        };
        var settingsItem = new ToolStripMenuItem(L.T("Настройки…"), null, (_, _) => OpenSettings()) { Font = Theme.BodyStrong, Tag = "Настройки…" };
        var liveItem = new ToolStripMenuItem(L.T("Исправление при наборе")) { Tag = "Исправление при наборе" };
        liveItem.DropDown = new ToolStripDropDownMenu { Font = Theme.Body, Renderer = new FluentMenuRenderer(Theme.Current()), ShowImageMargin = false, ShowCheckMargin = true };
        liveItem.DropDownOpening += (_, _) => FillLiveMenu(liveItem);
        liveItem.DropDownItems.Add("…"); // filled when opened
        menu.Items.AddRange(new ToolStripItem[]
        {
            settingsItem,
            _enabledItem,
            liveItem,
            new ToolStripSeparator(),
            new ToolStripMenuItem(L.T("Открыть config.json"), null, (_, _) => Open(AppConfig.ConfigPath)) { Tag = "Открыть config.json" },
            new ToolStripMenuItem(L.T("Перечитать config.json"), null, (_, _) => Reload()) { Tag = "Перечитать config.json" },
            new ToolStripSeparator(),
            new ToolStripMenuItem(L.T("Выход"), null, (_, _) => Quit()) { Tag = "Выход" },
        });

        _tray = new NotifyIcon { Icon = _iconOn, Visible = true, ContextMenuStrip = menu };
        _tray.MouseClick += (_, e) => { if (e.Button == MouseButtons.Left) OpenSettings(); };
        _tray.BalloonTipClicked += (_, _) => { var a = _balloonClick; _balloonClick = null; a?.Invoke(); };
        _tray.BalloonTipClosed += (_, _) => _balloonClick = null;
        WireFeedback();

        // A second launch (Start menu, installer) asks this copy to show its window; the installer asks it to quit.
        var ui = System.Threading.SynchronizationContext.Current ?? new WindowsFormsSynchronizationContext();
        Listen(Program.ShowEventName, () => ui.Post(_ => OpenSettings(), null));
        Listen(Program.QuitEventName, () => ui.Post(_ => Quit(), null));

        _updater = new Updater();
        _updater.Changed += OnUpdaterChanged;
        _updateTimer.Interval = 20_000; // first check shortly after start, then every 6 hours
        _updateTimer.Tick += (_, _) =>
        {
            _updateTimer.Interval = 6 * 60 * 60 * 1000;
            if (UpdateModes.Normalize(_fixer.Config.UpdateMode) != UpdateModes.Off) _ = _updater.CheckAsync();
        };
        _updateTimer.Start();
        UpdateTooltip();

        _hotkeys.Pressed += id =>
        {
            if (id == IdFix) _ = _fixer.FixAsync();
            else if (id == IdUndo && !_auto.TryUndo()) _ = _fixer.UndoAsync();
        };
        _auto = new AutoSwitch(() => _fixer.Config, () => _fixer.LayoutReady, () => _fixer.Enabled && !LivePaused,
            (_, word) => _fixer.Stats.AddLive(word.Length, word.Split(' ', StringSplitOptions.RemoveEmptyEntries).Length));
        var hkError = RegisterHotkeys();

        bool noKey = cfg.UseAi && !cfg.Providers.Any(p => p.Enabled && p.HasKey);
        if (configError != null) Notify(L.T("Ошибка в config.json: ") + configError, true);
        else if (hkError != null) Notify(hkError, true);
        else if (updatedTo != null) Notify(L.F("Retypo обновлён до версии {0} ✓", updatedTo), false);
        else if (noKey) Notify(L.T("Нужен бесплатный ключ нейросети — открываю настройки. Раскладка уже исправляется."), false);
        else Notify(cfg.LiveLayoutFix
            ? L.F("Работаю. Раскладка исправляется при наборе, {0} исправит весь текст", Hotkey.Pretty(cfg.HotkeyFix))
            : L.F("Работаю. {0} исправит весь текст в поле, выделять не нужно", Hotkey.Pretty(cfg.HotkeyFix)), false);
        Log.Write("started");

        if (noKey && configError == null)
        {
            // First run: open the AI page once the message loop is running.
            var t = new Timer { Interval = 300 };
            t.Tick += (_, _) => { t.Stop(); t.Dispose(); OpenSettings(SettingsForm.PageAi); };
            t.Start();
        }
    }

    private void Listen(string name, Action onSignal)
    {
        try
        {
            var ev = new System.Threading.EventWaitHandle(false, System.Threading.EventResetMode.AutoReset, name);
            _waits.Add(System.Threading.ThreadPool.RegisterWaitForSingleObject(ev, (_, _) => onSignal(), null, -1, false));
        }
        catch (Exception e) { Log.Write($"event {name}: {e.Message}"); }
    }

    /// <summary>
    /// Applies choices the installer left in setup.txt, and notices a version change.
    /// Returns the new version if Retypo was just updated.
    /// </summary>
    private static string? ApplyStartupChanges(AppConfig cfg)
    {
        bool save = false;
        var setupFile = System.IO.Path.Combine(AppConfig.AppDir, "setup.txt");
        try
        {
            if (System.IO.File.Exists(setupFile))
            {
                foreach (var line in System.IO.File.ReadAllLines(setupFile))
                    if (line.StartsWith("update_mode=", StringComparison.Ordinal))
                    {
                        cfg.UpdateMode = UpdateModes.Normalize(line["update_mode=".Length..].Trim());
                        save = true;
                    }
                    else if (line.StartsWith("ui_language=", StringComparison.Ordinal))
                    {
                        var lang = line["ui_language=".Length..].Trim();
                        cfg.UiLanguage = lang is L.Ru or L.Uk or L.En ? lang : "";
                        save = true;
                    }
                System.IO.File.Delete(setupFile);
            }
        }
        catch (Exception e) { Log.Write("setup.txt: " + e.Message); }

        if (AppConfig.CreatedNew)
        {
            // First run: recognize the languages of the keyboard layouts installed in Windows (Shift+Alt list).
            var installed = KeyMap.InstalledLanguages();
            if (installed.Count >= 2 && installed.Contains("en")) { cfg.Languages = installed; save = true; }
        }

        var now = Updater.Current.ToString(3);
        string? updated = cfg.LastVersion.Length > 0 && cfg.LastVersion != now ? now : null;
        if (cfg.LastVersion != now) { cfg.LastVersion = now; save = true; }
        if (save)
            try { cfg.Save(); } catch (Exception e) { Log.Write("config save failed: " + e.Message); }
        return updated;
    }

    private void OnUpdaterChanged()
    {
        var mode = UpdateModes.Normalize(_fixer.Config.UpdateMode);
        var v = _updater.Latest?.Version.ToString(3);
        switch (_updater.State)
        {
            case Updater.Phase.Available when mode == UpdateModes.Auto:
                _ = _updater.DownloadAsync();
                break;
            case Updater.Phase.Available when _announced != v && _settings == null:
                _announced = v;
                Notify(L.F("Доступна новая версия Retypo {0}. Нажмите, чтобы обновить", v), false, () => OpenSettings(SettingsForm.PageAbout));
                break;
            case Updater.Phase.Ready when mode == UpdateModes.Auto:
                if (Updater.CanInstallSilently && !_fixer.Busy && _settings == null) InstallUpdate();
                else if (_announced != v)
                {
                    _announced = v;
                    Notify(L.F("Обновление {0} скачано. Нажмите, чтобы установить", v), false, InstallUpdate);
                }
                break;
        }
    }

    /// <summary>Installs a downloaded update; Retypo restarts itself.</summary>
    public void InstallUpdate()
    {
        if (_updater.Install()) Quit();
        else if (_updater.Error != null) Notify(L.T("Обновление не установлено: ") + _updater.Error, true);
    }

    private string? RegisterHotkeys()
    {
        _hotkeys.UnregisterAll();
        var errors = new System.Collections.Generic.List<string>();
        foreach (var (id, text) in new[] { (IdFix, _fixer.Config.HotkeyFix), (IdUndo, _fixer.Config.HotkeyUndo) })
        {
            try
            {
                if (!_hotkeys.Register(id, Hotkey.Parse(text)))
                    errors.Add(L.F("{0} уже занято другой программой", Hotkey.Pretty(text)));
            }
            catch (FormatException e) { errors.Add(e.Message); }
        }
        return errors.Count > 0 ? L.T("Горячая клавиша: ") + string.Join("; ", errors) : null;
    }

    private void UpdateTooltip() =>
        _tray.Text = !_fixer.Enabled ? L.T("Retypo (выключен)")
            : $"Retypo — {Hotkey.Pretty(_fixer.Config.HotkeyFix)}" + (LivePaused ? L.T(" · набор на паузе") : "");

    private void Notify(string message, bool isError) => Notify(message, isError, null);

    private void Notify(string message, bool isError, Action? onClick)
    {
        _balloonClick = onClick;
        _tray.ShowBalloonTip(isError ? 5000 : 1500, "Retypo", message, isError ? ToolTipIcon.Warning : ToolTipIcon.None);
    }

    // ------------------------------------------------------------ typing-time fix: pause
    private DateTime _livePausedUntil = DateTime.MinValue;
    private bool LivePaused => DateTime.Now < _livePausedUntil;

    private void FillLiveMenu(ToolStripMenuItem parent)
    {
        var items = parent.DropDownItems;
        items.Clear();
        ((ToolStripDropDownMenu)parent.DropDown).Renderer = new FluentMenuRenderer(Theme.Current());
        var cfg = _fixer.Config;
        items.Add(new ToolStripMenuItem(L.T("Включено"), null, (_, _) => SetLive(c => c.LiveLayoutFix = !c.LiveLayoutFix)) { Checked = cfg.LiveLayoutFix });
        if (!cfg.LiveLayoutFix) return;
        items.Add(new ToolStripSeparator());
        if (LivePaused)
            items.Add(new ToolStripMenuItem(_livePausedUntil == DateTime.MaxValue
                ? L.T("Возобновить (пауза до перезапуска)")
                : L.F("Возобновить (пауза до {0:HH:mm})", _livePausedUntil), null, (_, _) => PauseLive(null)));
        else
        {
            items.Add(new ToolStripMenuItem(L.T("Пауза на 15 минут"), null, (_, _) => PauseLive(TimeSpan.FromMinutes(15))));
            items.Add(new ToolStripMenuItem(L.T("Пауза на 1 час"), null, (_, _) => PauseLive(TimeSpan.FromHours(1))));
            items.Add(new ToolStripMenuItem(L.T("Пауза до перезапуска"), null, (_, _) => PauseLive(TimeSpan.MaxValue)));
        }
        var app = _auto?.LastApp ?? "";
        if (app.Length > 0)
        {
            items.Add(new ToolStripSeparator());
            bool off = cfg.LiveExcludedApps.Contains(app, StringComparer.OrdinalIgnoreCase);
            items.Add(new ToolStripMenuItem(L.F("Не исправлять в {0}", app), null, (_, _) => ToggleLiveApp(app)) { Checked = off });
        }
    }

    private void PauseLive(TimeSpan? span)
    {
        _livePausedUntil = span == null ? DateTime.MinValue : span == TimeSpan.MaxValue ? DateTime.MaxValue : DateTime.Now + span.Value;
        UpdateTooltip();
        if (span == null) Notify(L.T("Исправление при наборе снова работает"), false);
        else Notify(span == TimeSpan.MaxValue ? L.T("Исправление при наборе на паузе до перезапуска. Горячая клавиша работает")
                                              : L.F("Исправление при наборе на паузе до {0:HH:mm}. Горячая клавиша работает", _livePausedUntil), false);
    }

    private void SetLive(Action<AppConfig> change)
    {
        var cfg = _fixer.Config;
        change(cfg);
        try { cfg.Save(); } catch (Exception e) { Notify(L.T("Не удалось сохранить настройки: ") + e.Message, true); }
        _fixer.Reconfigure(cfg);
        _settings?.Close(); // its copy of the settings is out of date now
    }

    private void ToggleLiveApp(string app)
    {
        var cfg = _fixer.Config;
        if (cfg.LiveExcludedApps.RemoveAll(a => a.Equals(app, StringComparison.OrdinalIgnoreCase)) == 0)
        {
            if (_settings != null) { _settings.AddLiveExcludedApp(app); return; } // saves and applies through the window
            cfg.LiveExcludedApps.Add(app);
            Notify(L.F("В {0} раскладка при наборе больше не исправляется", app), false);
        }
        SetLive(_ => { });
    }

    private void ToggleEnabled() => SetEnabled(!_fixer.Enabled);

    private void SetEnabled(bool on)
    {
        _fixer.Enabled = on;
        _enabledItem.Checked = _fixer.Enabled;
        _tray.Icon = _fixer.Enabled ? _iconOn : _iconOff;
        UpdateTooltip();
    }

    private void OpenSettings(int page = 0)
    {
        if (_settings != null)
        {
            _settings.ShowPage(page);
            _settings.Activate();
            return;
        }
        // Changes are saved as you make them (like Windows Settings) and applied right away.
        _settings = new SettingsForm(_fixer.Config, cfg => _fixer.Reconfigure(cfg), () => _fixer.Enabled, SetEnabled, page,
                                     _fixer.Stats, Quit, _updater, InstallUpdate);
        _settings.Reopen = OpenSettings; // after a language change
        _settings.LiveIgnoreSource = () => new System.Collections.Generic.List<string>(_fixer.Config.LiveIgnoreWords);
        // While the window is in front the global hotkeys are off, so new ones can be recorded in it.
        // They come back as soon as you switch to another window, even if this one stays open.
        _settings.Activated += (_, _) => _hotkeys.UnregisterAll();
        _settings.Deactivate += (_, _) => { RegisterHotkeys(); UpdateTooltip(); };
        _settings.FormClosed += (_, _) =>
        {
            _settings = null;
            var hkError = RegisterHotkeys();
            UpdateTooltip();
            if (hkError != null) Notify(hkError, true);
        };
        _settings.Show();
        _settings.Activate();
    }

    private void Reload()
    {
        try
        {
            var cfg = AppConfig.Load();
            _fixer.Reconfigure(cfg);
            var hkError = RegisterHotkeys();
            UpdateTooltip();
            int n = cfg.Providers.Count(p => p.Enabled && p.HasKey);
            Notify(hkError ?? L.F("Настройки перечитаны, нейросетей с ключом: {0}", n), hkError != null);
        }
        catch (Exception e)
        {
            Notify(L.T("Ошибка в config.json: ") + e.Message, true);
        }
    }

    private static void Open(string path)
    {
        try { Process.Start(new ProcessStartInfo(path) { UseShellExecute = true }); }
        catch (Exception e) { Log.Write("open failed: " + e.Message); }
    }

    private void Quit()
    {
        _updateTimer.Stop();
        _busyDelay.Dispose();
        _doneHold.Dispose();
        _auto.Dispose();
        _fixer.Stats.Save();
        foreach (var w in _waits) w.Unregister(null);
        _settings?.Close();
        _hotkeys.UnregisterAll();
        _tray.Visible = false;
        _tray.Dispose();
        ExitThread();
    }

    /// <summary>
    /// Windows keeps a PNG of the tray app's icon for its notifications (HKCU\Software\Classes\AppUserModelId\
    /// NotifyIconGeneratedAumid_*) and never refreshes it, so notifications kept showing the old logo after an update.
    /// Drop our stale entries (name Retypo/FixIt, PNG older than this exe); Windows makes them again from the new icon.
    /// </summary>
    private static void RefreshNotificationIcon()
    {
        try
        {
            var exeTime = System.IO.File.GetLastWriteTimeUtc(Environment.ProcessPath!);
            using var root = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(@"Software\Classes\AppUserModelId", true);
            if (root == null) return;
            foreach (var name in root.GetSubKeyNames())
            {
                if (!name.StartsWith("NotifyIconGeneratedAumid_", StringComparison.Ordinal)) continue;
                string? display, icon;
                using (var k = root.OpenSubKey(name))
                {
                    display = k?.GetValue("DisplayName") as string;
                    icon = k?.GetValue("IconUri") as string;
                }
                if (display is not ("Retypo" or "FixIt")) continue;
                bool stale = icon == null || !System.IO.File.Exists(icon) || System.IO.File.GetLastWriteTimeUtc(icon) < exeTime;
                if (!stale) continue;
                if (icon != null && icon.EndsWith(".png", StringComparison.OrdinalIgnoreCase) &&
                    System.IO.Path.GetFileName(icon).StartsWith("NotifyIconGeneratedAumid_", StringComparison.Ordinal))
                    try { System.IO.File.Delete(icon); } catch { /* in use */ }
                root.DeleteSubKeyTree(name, false);
                Log.Write("notification icon cache refreshed");
            }
        }
        catch (Exception e) { Log.Write("notification icon refresh: " + e.Message); }
    }

    /// <summary>The app logo (grey when disabled), optionally with a status dot in the corner.</summary>
    private static Icon MakeIcon(bool enabled, Color? dot = null)
    {
        int size = SystemInformation.SmallIconSize.Width * 2 > 32 ? 64 : 32;
        using var bmp = AppIcon.Render(size, enabled);
        if (dot is Color c)
        {
            using var g = Graphics.FromImage(bmp);
            g.SmoothingMode = SmoothingMode.AntiAlias;
            float d = size * 0.46f, x = size - d, y = size - d;
            using (var ring = new SolidBrush(Color.White)) g.FillEllipse(ring, x - size * 0.04f, y - size * 0.04f, d + size * 0.04f, d + size * 0.04f);
            using (var b = new SolidBrush(c)) g.FillEllipse(b, x, y, d - size * 0.04f, d - size * 0.04f);
        }
        return Icon.FromHandle(bmp.GetHicon());
    }

    // ------------------------------------------------------------ hotkey feedback in the tray
    // The hotkey is pressed many times a day: no pop-up, no animation. If the AI takes longer than 300 ms
    // the tray icon gets a blue dot ("working"); when it is done, a green dot for a moment ("fixed").
    private Icon? _iconBusy, _iconDone;
    private readonly Timer _busyDelay = new() { Interval = 300 };
    private readonly Timer _doneHold = new() { Interval = 900 };

    private void WireFeedback()
    {
        var t = Theme.Current();
        _iconBusy = MakeIcon(true, t.Dark ? Color.FromArgb(0, 120, 212) : t.On);
        _iconDone = MakeIcon(true, Color.FromArgb(16, 137, 62));
        _busyDelay.Tick += (_, _) => { _busyDelay.Stop(); if (_fixer.Busy) _tray.Icon = _iconBusy; };
        _doneHold.Tick += (_, _) => { _doneHold.Stop(); RestoreIcon(); };
        _fixer.Started += () => { _doneHold.Stop(); _busyDelay.Start(); };
        _fixer.Finished += outcome =>
        {
            _busyDelay.Stop();
            if (outcome is "fixed" or "undone") { _tray.Icon = _iconDone; _doneHold.Start(); }
            else RestoreIcon();
        };
    }

    private void RestoreIcon() => _tray.Icon = _fixer.Enabled ? _iconOn : _iconOff;
}

/// <summary>Hidden window that receives WM_HOTKEY.</summary>
internal sealed class HotkeyWindow : NativeWindow
{
    private readonly System.Collections.Generic.HashSet<int> _ids = new();
    public event Action<int>? Pressed;

    public HotkeyWindow() => CreateHandle(new CreateParams());

    public bool Register(int id, Hotkey hk)
    {
        bool ok = Native.RegisterHotKey(Handle, id, hk.Modifiers | Native.MOD_NOREPEAT, hk.Vk);
        if (ok) _ids.Add(id);
        return ok;
    }

    public void UnregisterAll()
    {
        foreach (var id in _ids) Native.UnregisterHotKey(Handle, id);
        _ids.Clear();
    }

    protected override void WndProc(ref Message m)
    {
        if (m.Msg == Native.WM_HOTKEY) Pressed?.Invoke(m.WParam.ToInt32());
        base.WndProc(ref m);
    }
}
