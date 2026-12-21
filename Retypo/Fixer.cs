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
    /// <summary>A hotkey fix or undo started.</summary>
    public event Action? Started;
    /// <summary>It ended: "fixed", "clean" (nothing to change), "undone", or null (skipped or failed).</summary>
    public event Action<string?>? Finished;
    private string? _outcome;
    /// <summary>The layout fixer once its word lists are loaded, else null.</summary>
    public LayoutFixer? LayoutReady => _layout is { IsCompletedSuccessfully: true } t ? t.Result : null;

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
        _outcome = null;
        Started?.Invoke();
        try { await action(); }
        catch (Exception e)
        {
            Log.Write("ERROR " + e);
            _outcome = null;
            _notify(L.T("Ошибка: ") + e.Message, true);
        }
        finally
        {
            _busy = false;
            Finished?.Invoke(_outcome);
        }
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
            if (reason == "password field") _notify(L.T("В полях для паролей Retypo не работает"), false);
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

        bool byUs = false; // nothing was selected, so Retypo selected the line or the whole field
        // The text stays as it was. If Retypo selected it, drop the selection: the next key typed would replace the whole text.
        void LeaveAsIs()
        {
            ClipboardHelper.Restore(saved);
            if (byUs && Native.GetForegroundWindow() == hwnd) Native.SendChord(Native.VK_RIGHT);
        }

        var text = await ClipboardHelper.CopySelectionAsync();
        var mode = NothingSelected.Normalize(Config.WhenNothingSelected);
        if (mode == NothingSelected.All && CodeEditors.Contains(app)) mode = NothingSelected.Line; // never the whole file
        if (text != null && ClipboardHelper.IsWholeLineCopy(app, text))
        {
            // VS Code, Visual Studio, Notepad++ and JetBrains copy the whole line when nothing is selected.
            // Pasting the fix would then add a second copy of the line, so treat it as "nothing selected".
            Log.Write("editor copied the whole line: treating as no selection");
            text = null;
            if (mode == NothingSelected.All) mode = NothingSelected.Line; // Ctrl+A in a code editor would take the whole file
        }
        if (string.IsNullOrEmpty(text) && mode == NothingSelected.Line)
        {
            byUs = true;
            Native.SendChord(Native.VK_SHIFT, Native.VK_HOME); // select from the cursor to the line start
            await Task.Delay(50);
            text = await ClipboardHelper.CopySelectionAsync();
        }
        else if (string.IsNullOrEmpty(text) && mode == NothingSelected.All)
        {
            byUs = true;
            Native.SendChord(Native.VK_CONTROL, Native.VK_A); // the whole text of the field
            await Task.Delay(50);
            text = await ClipboardHelper.CopySelectionAsync();
            if (text != null && text.Length > MaxWholeText)
            {
                Native.SendChord(Native.VK_RIGHT); // a whole document got selected: drop the selection
                ClipboardHelper.Restore(saved);
                _notify(L.F("Слишком много текста ({0}). Выделите нужный кусок и нажмите ещё раз", L.P(text.Length, "{0:N0} символ|{0:N0} символа|{0:N0} символов")), false);
                return;
            }
        }
        if (string.IsNullOrWhiteSpace(text))
        {
            if (byUs && !string.IsNullOrEmpty(text)) Native.SendChord(Native.VK_RIGHT); // only spaces in the field
            ClipboardHelper.Restore(saved);
            _notify(L.T("Нечего исправлять: текст не выделен"), false);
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
                provider = L.T("только раскладка, нет ключа нейросети");
            }
            catch (AllProvidersFailedException e)
            {
                LeaveAsIs();
                Record("error", "", core.Length);
                _notify(L.T("Не исправлено: ") + Shorten(e.Message, 220), true);
                return; // don't touch the text
            }
        }

        fixedText = Casing.Apply(fixedText, afterLayout, Config.Capitalization);

        if (Native.GetForegroundWindow() != hwnd)
        {
            ClipboardHelper.Restore(saved);
            _notify(L.T("Вы переключили окно, поэтому текст не тронут"), true);
            return;
        }

        var result = lead + fixedText + trail;
        if (result == text)
        {
            LeaveAsIs();
            Record("clean", provider, core.Length);
            _outcome = "clean";
            if (Config.NotifySuccess) _notify(L.T("Ошибок нет ✓"), false);
            return;
        }

        if (!SameText(await ClipboardHelper.CopySelectionAsync(), text))
        {
            // Edited, or the selection dropped, while the AI was working: a paste would land in the wrong place.
            ClipboardHelper.Restore(saved);
            _notify(L.T("Вы меняли текст, пока я работал, поэтому он не тронут"), true);
            return;
        }

        await PasteAsync(result, saved);
        _last = new LastFix(text, result, hwnd, DateTime.Now);
        Record("fixed", provider == L.T("только раскладка, нет ключа нейросети") ? "local" : provider, core.Length);
        Log.Write($"fixed {text.Length} chars via {provider}");
        _outcome = "fixed";
        if (Config.NotifySuccess) _notify(L.F("Исправлено ✓ ({0})", provider == "local" ? L.T("только раскладка") : provider), false);
    }

    private async Task DoUndoAsync()
    {
        if (_last == null) { _notify(L.T("Нечего возвращать"), false); return; }
        if (Native.GetForegroundWindow() != _last.Hwnd || DateTime.Now - _last.Time > TimeSpan.FromMinutes(5))
        {
            _notify(L.T("Вернуть можно только в том же окне и в течение 5 минут"), false);
            return;
        }
        await Native.WaitModifiersReleasedAsync();
        var saved = ClipboardHelper.Save();
        if (!await SelectBackAsync(_last.Fixed))
        {
            Native.SendChord(Native.VK_RIGHT);
            ClipboardHelper.Restore(saved);
            _notify(L.T("Текст уже изменился. Поставьте курсор сразу после исправленного текста и нажмите ещё раз"), true);
            return;
        }
        await PasteAsync(_last.Original, saved);
        _last = null;
        _outcome = "undone";
        if (Config.NotifySuccess) _notify(L.T("Вернул исходный текст"), false);
    }

    /// <summary>Equal except for spaces and line breaks, which some programs copy differently each time.</summary>
    private static bool SameText(string? a, string b) => a != null && Letters(a) == Letters(b);
    private static string Letters(string s) => string.Concat(s.Where(c => !char.IsWhiteSpace(c)));

    /// <summary>
    /// Selects the text just before the cursor if it is this one; false if something else is there, such as text typed since.
    /// Programs step over a joined emoji differently (one Shift+Left or several), so what got selected is checked and corrected.
    /// </summary>
    private static async Task<bool> SelectBackAsync(string text)
    {
        static string Lines(string s) => s.Replace("\r\n", "\n").Replace('\r', '\n');
        static int Steps(string s) => new System.Globalization.StringInfo(s).LengthInTextElements;
        text = Lines(text);
        Native.SendChord(Steps(text), Native.VK_SHIFT, Native.VK_LEFT);
        for (int i = 0; i < 8; i++)
        {
            await Task.Delay(50);
            var got = await ClipboardHelper.CopySelectionAsync();
            if (string.IsNullOrEmpty(got)) return false;
            got = Lines(got);
            if (got == text) return true;
            if (got.Length < text.Length && text.EndsWith(got, StringComparison.Ordinal))
                Native.SendChord(Steps(text[..^got.Length]), Native.VK_SHIFT, Native.VK_LEFT);
            else if (got.Length > text.Length && got.EndsWith(text, StringComparison.Ordinal))
                Native.SendChord(Steps(got[..^text.Length]), Native.VK_SHIFT, Native.VK_RIGHT);
            else return SameText(got, text);
        }
        return false;
    }

    private const int MaxWholeText = 4000;
    private static readonly System.Collections.Generic.HashSet<string> CodeEditors = new(StringComparer.OrdinalIgnoreCase)
    {
        "code.exe", "cursor.exe", "devenv.exe", "notepad++.exe", "sublime_text.exe", "idea64.exe", "pycharm64.exe",
        "rider64.exe", "webstorm64.exe", "clion64.exe", "goland64.exe", "phpstorm64.exe", "studio64.exe",
    };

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
