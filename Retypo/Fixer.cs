using System;
using System.Linq;
using System.Threading.Tasks;

namespace Retypo;

/// <summary>The hotkey flow: copy selection -> layout fix -> AI -> paste back; and undo.</summary>
internal sealed class Fixer
{
    private sealed record LastFix(string Original, string Fixed, IntPtr Hwnd, DateTime Time);

    private readonly Action<string, bool> _notify; // (message, isError)
    private bool _busy;
    private LastFix? _last;
    private Task<LayoutFixer>? _layout;

    public AppConfig Config { get; private set; }
    public Stats Stats { get; } = Stats.Load();
    public bool Enabled { get; set; } = true;
    public bool Busy => _busy;

    public Fixer(AppConfig cfg, Action<string, bool> notify)
    {
        _notify = notify;
        Config = cfg;
        Reconfigure(cfg);
    }

    public void Reconfigure(AppConfig cfg)
    {
        Config = cfg;
        _layout = LayoutFixer.CreateAsync(cfg.Languages); // loads word lists in the background
    }

    public Task FixAsync() => Guard(DoFixAsync);
    public Task UndoAsync() => Guard(DoUndoAsync);

    private async Task Guard(Func<Task> action)
    {
        if (_busy) return;
        _busy = true;
        try { await action(); }
        catch (Exception e)
        {
            Log.Write("ERROR " + e);
            _notify("Ошибка: " + e.Message, true);
        }
        finally { _busy = false; }
    }

    private async Task<string?> BlockedReasonAsync()
    {
        if (!Enabled) return "disabled";
        var proc = Native.ForegroundProcessName();
        if (proc.Length > 0 && Config.ExcludedApps.Any(a =>
                string.Equals(a.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) ? a : a + ".exe", proc,
                    StringComparison.OrdinalIgnoreCase)))
            return "excluded app " + proc;
        if (await PasswordField.IsFocusedAsync()) return "password field";
        return null;
    }

    private static (string lead, string core, string trail) SplitWhitespace(string s)
    {
        var core = s.Trim();
        if (core.Length == 0) return (s, "", "");
        int start = s.IndexOf(core, StringComparison.Ordinal);
        return (s[..start], core, s[(start + core.Length)..]);
    }

    private async Task PasteAsync(string text, System.Windows.Forms.DataObject? saved)
    {
        ClipboardHelper.SetText(text);
        await Task.Delay(30);
        Native.SendChord(Native.VK_CONTROL, Native.VK_V);
        if (Config.RestoreClipboard)
        {
            await Task.Delay(Config.RestoreDelayMs); // the app reads the clipboard after it gets Ctrl+V
            ClipboardHelper.Restore(saved);
        }
    }

    private async Task DoFixAsync()
    {
        var reason = await BlockedReasonAsync();
        if (reason != null)
        {
            Log.Write("skipped: " + reason);
            if (reason == "password field") _notify("В полях для паролей Retypo не работает", false);
            return;
        }

        await Native.WaitModifiersReleasedAsync();
        var hwnd = Native.GetForegroundWindow();
        var app = Native.ForegroundProcessName();
        var saved = ClipboardHelper.Save();
        var sw = System.Diagnostics.Stopwatch.StartNew();
        void Record(string result, string prov, int chars)
        {
            Stats.Add(new FixRecord { Time = DateTime.Now, App = app, Result = result, Provider = prov, Ms = (int)sw.ElapsedMilliseconds, Chars = chars });
            Stats.Save();
        }

        var text = await ClipboardHelper.CopySelectionAsync();
        if (text != null && ClipboardHelper.IsWholeLineCopy(app, text))
        {
            // VS Code, Visual Studio, Notepad++ and JetBrains copy the whole line when nothing is selected.
            // Pasting the fix would then add a second copy of the line, so treat it as "nothing selected".
            Log.Write("editor copied the whole line: treating as no selection");
            text = null;
        }
        if (string.IsNullOrEmpty(text) && Config.SelectLineIfNothingSelected)
        {
            Native.SendChord(Native.VK_SHIFT, Native.VK_HOME); // select from the cursor to the line start
            await Task.Delay(50);
            text = await ClipboardHelper.CopySelectionAsync();
        }
        if (string.IsNullOrWhiteSpace(text))
        {
            ClipboardHelper.Restore(saved);
            _notify("Нечего исправлять: текст не выделен", false);
            return;
        }

        var (lead, core, trail) = SplitWhitespace(text);
        string fixedText = core, provider = "local";
        if (Config.LocalLayoutFix && _layout != null)
            fixedText = (await _layout).Fix(fixedText);
        var afterLayout = fixedText;

        if (Config.UseAi)
        {
            try
            {
                (fixedText, provider) = await AiClient.CorrectAsync(fixedText, Config);
            }
            catch (NoProvidersException)
            {
                provider = "только раскладка, нет ключа нейросети";
            }
            catch (AllProvidersFailedException e)
            {
                ClipboardHelper.Restore(saved);
                Record("error", "", core.Length);
                _notify("Не исправлено: " + Shorten(e.Message, 220), true);
                return; // don't touch the text
            }
        }

        fixedText = Casing.Apply(fixedText, afterLayout, Config.Capitalization);

        if (Native.GetForegroundWindow() != hwnd)
        {
            ClipboardHelper.Restore(saved);
            _notify("Вы переключили окно, поэтому текст не тронут", true);
            return;
        }

        var result = lead + fixedText + trail;
        if (result == text)
        {
            ClipboardHelper.Restore(saved);
            Record("clean", provider, core.Length);
            if (Config.NotifySuccess) _notify("Ошибок нет ✓", false);
            return;
        }

        await PasteAsync(result, saved);
        _last = new LastFix(text, result, hwnd, DateTime.Now);
        Record("fixed", provider.StartsWith("только") ? "local" : provider, core.Length);
        Log.Write($"fixed {text.Length} chars via {provider}");
        if (Config.NotifySuccess) _notify($"Исправлено ✓ ({provider})", false);
    }

    private async Task DoUndoAsync()
    {
        if (_last == null) { _notify("Нечего возвращать", false); return; }
        if (Native.GetForegroundWindow() != _last.Hwnd || DateTime.Now - _last.Time > TimeSpan.FromMinutes(5))
        {
            _notify("Вернуть можно только в том же окне и в течение 5 минут", false);
            return;
        }
        await Native.WaitModifiersReleasedAsync();
        var saved = ClipboardHelper.Save();
        // The cursor is right after the pasted text: select it back, then paste the original.
        // Count what the user sees as characters: an emoji is one Shift+Left, not two UTF-16 units.
        int n = new System.Globalization.StringInfo(_last.Fixed.Replace("\r\n", "\n")).LengthInTextElements;
        Native.SendChord(n, Native.VK_SHIFT, Native.VK_LEFT);
        await Task.Delay(50);
        await PasteAsync(_last.Original, saved);
        _last = null;
        _notify("Вернул исходный текст", false);
    }

    private static string Shorten(string s, int n) => s.Length <= n ? s : s[..n] + "…";
}

/// <summary>UI Automation check: is the focused control a password box? Works in most apps and browsers.</summary>
internal static class PasswordField
{
    public static async Task<bool> IsFocusedAsync()
    {
        var check = Task.Run(() =>
        {
            try
            {
                var el = System.Windows.Automation.AutomationElement.FocusedElement;
                return el != null && el.Current.IsPassword;
            }
            catch { return false; }
        });
        // UI Automation can hang on a frozen app: don't wait for it more than 300 ms.
        var done = await Task.WhenAny(check, Task.Delay(300));
        return done == check && check.Result;
    }
}
