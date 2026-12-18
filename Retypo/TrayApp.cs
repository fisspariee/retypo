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
            configError = e.Message + (copy != null ? $" (копия сохранена: {System.IO.Path.GetFileName(copy)})" : "");
        }
        string? updatedTo = configError == null ? ApplyStartupChanges(cfg) : null;
        Updater.CleanUp();

        _fixer = new Fixer(cfg, Notify);

        _enabledItem = new ToolStripMenuItem("Включено", null, (_, _) => ToggleEnabled()) { Checked = true };
        var menu = new ContextMenuStrip { Font = Theme.Body, Renderer = new FluentMenuRenderer(Theme.Current()), Padding = new Padding(0, 4, 0, 4) };
        menu.Opening += (_, _) => menu.Renderer = new FluentMenuRenderer(Theme.Current()); // follow light/dark changes
        var settingsItem = new ToolStripMenuItem("Настройки…", null, (_, _) => OpenSettings()) { Font = Theme.BodyStrong };
        menu.Items.AddRange(new ToolStripItem[]
        {
            settingsItem,
            _enabledItem,
            new ToolStripSeparator(),
            new ToolStripMenuItem("Открыть config.json", null, (_, _) => Open(AppConfig.ConfigPath)),
            new ToolStripMenuItem("Перечитать config.json", null, (_, _) => Reload()),
            new ToolStripSeparator(),
            new ToolStripMenuItem("Выход", null, (_, _) => Quit()),
        });

        _tray = new NotifyIcon { Icon = _iconOn, Visible = true, ContextMenuStrip = menu };
        _tray.MouseClick += (_, e) => { if (e.Button == MouseButtons.Left) OpenSettings(); };
        _tray.BalloonTipClicked += (_, _) => { var a = _balloonClick; _balloonClick = null; a?.Invoke(); };
        _tray.BalloonTipClosed += (_, _) => _balloonClick = null;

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
            else if (id == IdUndo) _ = _fixer.UndoAsync();
        };
        var hkError = RegisterHotkeys();

        bool noKey = cfg.UseAi && !cfg.Providers.Any(p => p.Enabled && p.HasKey);
        if (configError != null) Notify("Ошибка в config.json: " + configError, true);
        else if (hkError != null) Notify(hkError, true);
        else if (updatedTo != null) Notify($"Retypo обновлён до версии {updatedTo} ✓", false);
        else if (noKey) Notify("Нужен бесплатный ключ нейросети — открываю настройки. Раскладка уже исправляется.", false);
        else Notify($"Работаю. Выделите текст и нажмите {Hotkey.Pretty(cfg.HotkeyFix)}", false);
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
                System.IO.File.Delete(setupFile);
            }
        }
        catch (Exception e) { Log.Write("setup.txt: " + e.Message); }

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
                Notify($"Доступна новая версия Retypo {v}. Нажмите, чтобы обновить", false, () => OpenSettings(SettingsForm.PageAbout));
                break;
            case Updater.Phase.Ready when mode == UpdateModes.Auto:
                if (Updater.CanInstallSilently && !_fixer.Busy && _settings == null) InstallUpdate();
                else if (_announced != v)
                {
                    _announced = v;
                    Notify($"Обновление {v} скачано. Нажмите, чтобы установить", false, InstallUpdate);
                }
                break;
        }
    }

    /// <summary>Installs a downloaded update; Retypo restarts itself.</summary>
    public void InstallUpdate()
    {
        if (_updater.Install()) Quit();
        else if (_updater.Error != null) Notify("Обновление не установлено: " + _updater.Error, true);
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
                    errors.Add($"{Hotkey.Pretty(text)} уже занято другой программой");
            }
            catch (FormatException e) { errors.Add(e.Message); }
        }
        return errors.Count > 0 ? "Горячая клавиша: " + string.Join("; ", errors) : null;
    }

    private void UpdateTooltip() =>
        _tray.Text = _fixer.Enabled ? $"Retypo — {Hotkey.Pretty(_fixer.Config.HotkeyFix)}" : "Retypo (выключен)";

    private void Notify(string message, bool isError) => Notify(message, isError, null);

    private void Notify(string message, bool isError, Action? onClick)
    {
        _balloonClick = onClick;
        _tray.ShowBalloonTip(isError ? 5000 : 1500, "Retypo", message, isError ? ToolTipIcon.Warning : ToolTipIcon.None);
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
            Notify(hkError ?? $"Настройки перечитаны, нейросетей с ключом: {n}", hkError != null);
        }
        catch (Exception e)
        {
            Notify("Ошибка в config.json: " + e.Message, true);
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
        foreach (var w in _waits) w.Unregister(null);
        _settings?.Close();
        _hotkeys.UnregisterAll();
        _tray.Visible = false;
        _tray.Dispose();
        ExitThread();
    }

    /// <summary>The app logo (grey when disabled).</summary>
    private static Icon MakeIcon(bool enabled)
    {
        int size = SystemInformation.SmallIconSize.Width * 2 > 32 ? 64 : 32;
        using var bmp = AppIcon.Render(size, enabled);
        return Icon.FromHandle(bmp.GetHicon());
    }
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
