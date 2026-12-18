using System;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Text;
using System.Linq;
using System.Windows.Forms;

namespace FixIt;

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

    public TrayApp()
    {
        AppConfig cfg;
        string? configError = null;
        try { cfg = AppConfig.Load(); }
        catch (Exception e) { cfg = new AppConfig(); configError = e.Message; }

        _fixer = new Fixer(cfg, Notify);

        _enabledItem = new ToolStripMenuItem("Включено", null, (_, _) => ToggleEnabled()) { Checked = true };
        var menu = new ContextMenuStrip { Font = Theme.Body };
        var settingsItem = new ToolStripMenuItem("Настройки…", null, (_, _) => OpenSettings()) { Font = Theme.Bold };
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
        else if (noKey) Notify("Нужен бесплатный ключ нейросети — открываю настройки. Раскладка уже исправляется.", false);
        else Notify($"Работаю. Выделите текст и нажмите {Hotkey.Pretty(cfg.HotkeyFix)}", false);
        Log.Write("started");

        if (noKey && configError == null)
        {
            // First run: open the AI page once the message loop is running.
            var t = new Timer { Interval = 300 };
            t.Tick += (_, _) => { t.Stop(); t.Dispose(); OpenSettings(1); };
            t.Start();
        }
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
        _tray.Text = _fixer.Enabled ? $"FixIt — {Hotkey.Pretty(_fixer.Config.HotkeyFix)}" : "FixIt (выключен)";

    private void Notify(string message, bool isError)
    {
        _tray.ShowBalloonTip(isError ? 5000 : 1500, "FixIt", message, isError ? ToolTipIcon.Warning : ToolTipIcon.None);
    }

    private void ToggleEnabled()
    {
        _fixer.Enabled = !_fixer.Enabled;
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
        // While the window is open the global hotkeys are off, so they can be recorded in it.
        _hotkeys.UnregisterAll();
        _settings = new SettingsForm(_fixer.Config, page);
        _settings.FormClosed += (_, _) =>
        {
            var saved = _settings?.Saved;
            _settings = null;
            if (saved != null) _fixer.Reconfigure(saved);
            var hkError = RegisterHotkeys();
            UpdateTooltip();
            if (hkError != null) Notify(hkError, true);
            else if (saved != null) Notify("Настройки сохранены", false);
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
        _settings?.Close();
        _hotkeys.UnregisterAll();
        _tray.Visible = false;
        _tray.Dispose();
        ExitThread();
    }

    /// <summary>Green rounded square with a white "F" (grey when disabled).</summary>
    private static Icon MakeIcon(bool enabled)
    {
        using var bmp = new Bitmap(32, 32);
        using (var g = Graphics.FromImage(bmp))
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
            using var path = new GraphicsPath();
            const int r = 8;
            path.AddArc(1, 1, r * 2, r * 2, 180, 90);
            path.AddArc(31 - r * 2, 1, r * 2, r * 2, 270, 90);
            path.AddArc(31 - r * 2, 31 - r * 2, r * 2, r * 2, 0, 90);
            path.AddArc(1, 31 - r * 2, r * 2, r * 2, 90, 90);
            path.CloseFigure();
            using var fill = new SolidBrush(enabled ? Color.FromArgb(46, 160, 67) : Color.FromArgb(130, 130, 130));
            g.FillPath(fill, path);
            using var font = new Font("Segoe UI", 17, FontStyle.Bold, GraphicsUnit.Pixel);
            var sf = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center };
            g.DrawString("F", font, Brushes.White, new RectangleF(0, 1, 32, 32), sf);
        }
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
