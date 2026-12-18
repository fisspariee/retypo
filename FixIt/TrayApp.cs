using System;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Text;
using System.Linq;
using System.Windows.Forms;
using Microsoft.Win32;

namespace FixIt;

/// <summary>Tray icon, menu and global hotkeys.</summary>
internal sealed class TrayApp : ApplicationContext
{
    private const int IdFix = 1, IdUndo = 2;
    private const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";

    private readonly NotifyIcon _tray;
    private readonly HotkeyWindow _hotkeys = new();
    private readonly Fixer _fixer;
    private readonly ToolStripMenuItem _enabledItem, _startupItem;
    private readonly Icon _iconOn = MakeIcon(true), _iconOff = MakeIcon(false);

    public TrayApp()
    {
        AppConfig cfg;
        string? configError = null;
        try { cfg = AppConfig.Load(); }
        catch (Exception e) { cfg = new AppConfig(); configError = e.Message; }

        _fixer = new Fixer(cfg, Notify);

        _enabledItem = new ToolStripMenuItem("Enabled", null, (_, _) => ToggleEnabled()) { Checked = true };
        _startupItem = new ToolStripMenuItem("Start with Windows", null, (_, _) => ToggleStartup())
        {
            Checked = IsStartupEnabled(),
        };
        var menu = new ContextMenuStrip();
        menu.Items.AddRange(new ToolStripItem[]
        {
            _enabledItem,
            new ToolStripMenuItem("Settings (config.json)", null, (_, _) => Open(AppConfig.ConfigPath)),
            new ToolStripMenuItem("Reload settings", null, (_, _) => Reload()),
            _startupItem,
            new ToolStripMenuItem("Open folder", null, (_, _) => Open(AppConfig.AppDir)),
            new ToolStripSeparator(),
            new ToolStripMenuItem("Quit", null, (_, _) => Quit()),
        });

        _tray = new NotifyIcon { Icon = _iconOn, Visible = true, ContextMenuStrip = menu };
        _tray.DoubleClick += (_, _) => ToggleEnabled();
        UpdateTooltip();

        _hotkeys.Pressed += id =>
        {
            if (id == IdFix) _ = _fixer.FixAsync();
            else if (id == IdUndo) _ = _fixer.UndoAsync();
        };
        var hkError = RegisterHotkeys();

        if (configError != null) Notify("config.json error: " + configError, true);
        else if (hkError != null) Notify(hkError, true);
        else if (cfg.UseAi && !cfg.Providers.Any(p => p.Enabled && p.HasKey))
            Notify("No API key yet: open Settings and paste a free key. The layout fix already works.", false);
        else Notify($"Running. Select text and press {Pretty(cfg.HotkeyFix)}", false);
        Log.Write("started");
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
                    errors.Add($"{Pretty(text)} is already used by another program");
            }
            catch (FormatException e) { errors.Add(e.Message); }
        }
        return errors.Count > 0 ? "Hotkey problem: " + string.Join("; ", errors) : null;
    }

    private static string Pretty(string hotkey) =>
        string.Join("+", hotkey.Split('+').Select(k => k.Trim().Length <= 1 ? k.Trim().ToUpperInvariant()
            : char.ToUpperInvariant(k.Trim()[0]) + k.Trim()[1..]));

    private void UpdateTooltip() =>
        _tray.Text = _fixer.Enabled ? $"FixIt ({Pretty(_fixer.Config.HotkeyFix)})" : "FixIt (disabled)";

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

    private void Reload()
    {
        try
        {
            var cfg = AppConfig.Load();
            _fixer.Reconfigure(cfg);
            var hkError = RegisterHotkeys();
            UpdateTooltip();
            int n = cfg.Providers.Count(p => p.Enabled && p.HasKey);
            Notify(hkError ?? $"Settings reloaded, {n} AI provider(s) ready", hkError != null);
        }
        catch (Exception e)
        {
            Notify("config.json error: " + e.Message, true);
        }
    }

    private static bool IsStartupEnabled()
    {
        using var k = Registry.CurrentUser.OpenSubKey(RunKey);
        return k?.GetValue("FixIt") is string s && s.Contains(Environment.ProcessPath ?? "\0", StringComparison.OrdinalIgnoreCase);
    }

    private void ToggleStartup()
    {
        using var k = Registry.CurrentUser.CreateSubKey(RunKey);
        if (IsStartupEnabled()) k.DeleteValue("FixIt", false);
        else k.SetValue("FixIt", $"\"{Environment.ProcessPath}\"");
        _startupItem.Checked = IsStartupEnabled();
    }

    private static void Open(string path)
    {
        try { Process.Start(new ProcessStartInfo(path) { UseShellExecute = true }); }
        catch (Exception e) { Log.Write("open failed: " + e.Message); }
    }

    private void Quit()
    {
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
