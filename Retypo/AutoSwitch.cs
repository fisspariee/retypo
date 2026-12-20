using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;

namespace Retypo;

/// <summary>
/// Fixes the keyboard layout while you type, like Punto Switcher: when a word typed in the wrong layout
/// ("ghbdtn") is finished with a space, it is erased, typed again in the right layout ("привет ") and the
/// keyboard layout is switched. The undo hotkey right after puts the word back and remembers not to touch it.
/// Works only in text fields (checked through UI Automation), never in password fields, games or excluded apps.
/// Nothing typed is stored or sent anywhere: the word lives in memory until the next space.
/// </summary>
internal sealed class AutoSwitch : IDisposable
{
    private sealed record PrevWord((ushort vk, bool shift)[] Keys, string Typed, string Lang, bool Caps);
    private sealed record LastSwitch(string Original, string Converted, IntPtr Hwnd, IntPtr OriginalLayout, DateTime Time);

    private readonly Func<AppConfig> _config;
    private readonly Func<LayoutFixer?> _fixer;
    private readonly Func<bool> _enabled;
    private readonly Action<string, string> _record; // (app, word) for stats; the word itself isn't stored
    private SynchronizationContext _ui = null!; // the hook thread's own message loop
    private readonly HookProc _keyProc, _mouseProc; // keep the delegates alive while the hooks exist
    private IntPtr _keyHook, _mouseHook, _focusHook, _foreHook;
    private readonly WinEventProc _focusProc; // kept alive like the hook delegates

    private readonly List<(ushort vk, bool shift)> _keys = new();
    private readonly List<PrevWord> _history = new(); // words of this line left as typed, each followed by one space
    private bool _dirty;            // not a word we can follow (too long…)
    private bool _edited;           // the word started right after Backspace went past the start of the word: what's before it is unknown
    private IntPtr _hwnd;
    private string? _prevLang;
    private string? _recentCyr;     // ru or uk, whichever was typed or switched to last      // language of the previous word, for 2-letter words like "yf" (на)
    private Task<bool>? _fieldOk;   // is the focused control a text field (not a password)? checked when a word starts
    private LastSwitch? _last;
    private int _keysSinceSwitch;
    private volatile bool _busy;

    public AutoSwitch(Func<AppConfig> config, Func<LayoutFixer?> fixer, Func<bool> enabled, Action<string, string> record)
    {
        _config = config;
        _fixer = fixer;
        _enabled = enabled;
        _record = record;
        _keyProc = KeyboardHook;
        _mouseProc = MouseHook;
        _focusProc = OnFocusEvent;
        // Own thread and message loop: if the settings window is busy drawing, typing in other apps must not lag.
        using var ready = new ManualResetEventSlim();
        var thread = new Thread(() =>
        {
            var ctx = new System.Windows.Forms.WindowsFormsSynchronizationContext();
            SynchronizationContext.SetSynchronizationContext(ctx);
            _ui = ctx;
            var module = GetModuleHandle(null);
            _keyHook = SetWindowsHookEx(WH_KEYBOARD_LL, _keyProc, module, 0);
            _mouseHook = SetWindowsHookEx(WH_MOUSE_LL, _mouseProc, module, 0);
            if (_keyHook == IntPtr.Zero) Log.Write("auto switch: keyboard hook failed " + Marshal.GetLastWin32Error());
            // Check the focused control as soon as focus moves, not when the first word is done:
            // the first UI Automation call into a browser can take a second or more.
            _focusHook = SetWinEventHook(EVENT_OBJECT_FOCUS, EVENT_OBJECT_FOCUS, IntPtr.Zero, _focusProc, 0, 0, WINEVENT_OUTOFCONTEXT | WINEVENT_SKIPOWNPROCESS);
            _foreHook = SetWinEventHook(EVENT_SYSTEM_FOREGROUND, EVENT_SYSTEM_FOREGROUND, IntPtr.Zero, _focusProc, 0, 0, WINEVENT_OUTOFCONTEXT | WINEVENT_SKIPOWNPROCESS);
            ready.Set();
            KickFocusCheck(); // also warms up UI Automation
            System.Windows.Forms.Application.Run();
            if (_focusHook != IntPtr.Zero) UnhookWinEvent(_focusHook);
            if (_foreHook != IntPtr.Zero) UnhookWinEvent(_foreHook);
            if (_keyHook != IntPtr.Zero) UnhookWindowsHookEx(_keyHook);
            if (_mouseHook != IntPtr.Zero) UnhookWindowsHookEx(_mouseHook);
            _keyHook = _mouseHook = IntPtr.Zero;
        }) { IsBackground = true, Name = "Retypo typing hook" };
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        ready.Wait(5000);
    }

    public void Dispose() => _ui?.Post(_ => System.Windows.Forms.Application.ExitThread(), null);

    private void Reset(bool keepLang = false, bool keepHistory = false)
    {
        _keys.Clear();
        if (!keepHistory) _history.Clear();
        _dirty = false;
        _edited = false;
        _fieldOk = null;
        if (!keepLang) _prevLang = null;
    }

    // ------------------------------------------------------------ hooks
    private IntPtr MouseHook(int code, IntPtr wParam, IntPtr lParam)
    {
        if (code >= 0 && (int)wParam is WM_LBUTTONDOWN or WM_RBUTTONDOWN or WM_MBUTTONDOWN)
        {
            Reset(); // the cursor may have moved: the word we were following is gone
            _last = null;
            _stickyYes = IntPtr.Zero;
        }
        return CallNextHookEx(IntPtr.Zero, code, wParam, lParam);
    }

    private IntPtr KeyboardHook(int code, IntPtr wParam, IntPtr lParam)
    {
        if (code >= 0)
        {
            var k = Marshal.PtrToStructure<KBDLLHOOKSTRUCT>(lParam);
            bool down = (int)wParam is WM_KEYDOWN or WM_SYSKEYDOWN;
            bool injected = (k.flags & LLKHF_INJECTED) != 0;
            if (injected && k.dwExtraInfo == Native.OwnMarker)
            {
                if (down) _ui.Post(_ => Replay(final: false), null); // everything typed before it has passed this hook
                return (IntPtr)1;
            }
            if (down)
                try
                {
                    // Keys sent by programs are ignored (RETYPO_LIVE_INJECTED=1 lets test keys through, never Retypo's own).
                    if (!injected || (AcceptInjected && k.dwExtraInfo != Native.OwnInput))
                    {
                        if (_queue != null && Hold((ushort)k.vkCode)) return (IntPtr)1; // typed while a word is being fixed: comes after it
                        if (OnKey((ushort)k.vkCode)) return (IntPtr)1; // swallow the space: it is typed again after the fixed word
                    }
                }
                catch (Exception e) { Log.Write("auto switch: " + e.Message); Reset(); }
        }
        return CallNextHookEx(IntPtr.Zero, code, wParam, lParam);
    }

    private static bool IsUndoHotkey(AppConfig cfg, ushort vk)
    {
        try
        {
            var hk = Hotkey.Parse(cfg.HotkeyUndo);
            if (hk.Vk != vk) return false;
            bool ctrl = Down(0x11), alt = Down(0x12), shift = Down(0x10), win = Down(0x5B) || Down(0x5C);
            return ctrl == ((hk.Modifiers & Native.MOD_CONTROL) != 0) && alt == ((hk.Modifiers & Native.MOD_ALT) != 0) &&
                   shift == ((hk.Modifiers & Native.MOD_SHIFT) != 0) && win == ((hk.Modifiers & Native.MOD_WIN) != 0);
        }
        catch { return false; }
    }

    private static readonly bool AcceptInjected = Environment.GetEnvironmentVariable("RETYPO_LIVE_INJECTED") == "1";

    private static readonly bool Debug = Environment.GetEnvironmentVariable("RETYPO_LIVE_DEBUG") == "1";

    private static bool Down(int vk) => (GetAsyncKeyState(vk) & 0x8000) != 0;

    /// <summary>Returns true to swallow the key.</summary>
    private bool OnKey(ushort vk)
    {
        if (vk is 0x10 or 0xA0 or 0xA1 or 0x11 or 0xA2 or 0xA3 or 0x12 or 0xA4 or 0xA5 or 0x14) return false; // modifiers, Caps Lock
        var cfg = _config();
        if (!cfg.LiveLayoutFix || !_enabled() || _busy) { Reset(); return false; }

        var hwnd = GetForegroundWindow();
        if (hwnd != _hwnd)
        {
            Reset(); _hwnd = hwnd; _last = null; _stickyYes = IntPtr.Zero; _chatOpen = false;
            var app = Native.ForegroundProcessName();
            if (app.Length > 0 && !app.Equals("retypo.exe", StringComparison.OrdinalIgnoreCase)) LastApp = app;
        }

        if (Down(0x11) || Down(0x12) || Down(0x5B) || Down(0x5C)) // shortcuts
        {
            Reset();
            _stickyYes = IntPtr.Zero;
            // The undo hotkey itself must not cancel what it is about to undo (the hook sees it before the app does).
            if (!IsUndoHotkey(cfg, vk)) _keysSinceSwitch++;
            return false;
        }
        _keysSinceSwitch++;

        bool game = IsGameWithChat(hwnd);
        if (game)
        {
            // Minecraft has no text fields Windows can see: follow its chat instead. T or / opens it, Enter or Esc closes it.
            if (!_chatOpen)
            {
                if (vk is 0x54 or 0xBF) _chatOpen = true;
                Reset(); return false; // walking, jumping…
            }
            if (vk is 0x0D or 0x1B) { _chatOpen = false; Reset(keepLang: true); return false; }
        }

        if (vk == 0x20) return OnSpace(cfg, hwnd);
        if (vk == 0x08) // Backspace
        {
            BackspaceTracked();
            return false;
        }
        if (vk == 0x0D) { Reset(keepLang: true); return false; } // Enter: new line, same language
        if (vk is 0x09 or 0x1B) _stickyYes = IntPtr.Zero;           // Tab, Esc: focus may move
        if (!KeyMap.IsTyping(vk)) { Reset(); return false; }        // arrows, Home, Tab, F-keys…

        if (_keys.Count == 0 && !_dirty) _fieldOk = game ? Task.FromResult(true) : FieldCheckFor(hwnd);
        if (_keys.Count >= 40) _dirty = true; // not a word
        _keys.Add((vk, Down(0x10)));
        return false;
    }

    private void BackspaceTracked()
    {
        if (_keys.Count > 0) { _keys.RemoveAt(_keys.Count - 1); return; }
        if (!_edited && _history.Count > 0)
        {
            // Back over the space into the word before it, which we know: follow that word again.
            var last = _history[^1];
            _history.RemoveAt(_history.Count - 1);
            _keys.AddRange(last.Keys);
            _fieldOk ??= Task.FromResult(true);
            return;
        }
        _edited = true; // somewhere in text we didn't see typed: checked when the word is done
        _history.Clear();
    }

    private bool OnSpace(AppConfig cfg, IntPtr hwnd)
    {
        if (_keys.Count == 0 || _dirty) { Reset(keepLang: true); return false; }
        var keys = _keys.ToArray();
        var field = _fieldOk;
        bool edited = _edited;
        Reset(keepLang: true, keepHistory: true);

        var hkl = GetKeyboardLayout(GetWindowThreadProcessId(hwnd, out _));
        var cur = KeyMap.LangOf(hkl);
        var fixer = _fixer();
        if (cur == null || fixer == null) { _prevLang = null; return false; }

        bool caps = (GetKeyState(0x14) & 1) != 0;
        var typed = KeyMap.Text(keys, cur, caps);
        if (cur != "en") _recentCyr = cur;
        var targets = cfg.Languages.Where(l => l != cur && (l == "en") != (cur == "en")).ToList(); // only Latin <-> Cyrillic
        var cands = targets.Select(l => (KeyMap.Text(keys, l, caps), l)).ToList();
        var result = cands.Count == 0 ? null : fixer.FixLive(typed, cur, cands, _prevLang, _recentCyr);
        if (result == null || cfg.LiveIgnoreWords.Contains(typed.ToLowerInvariant()) ||
            cfg.LiveIgnoreWords.Contains(Core(result.Value.text).ToLowerInvariant()) || KeyMap.ScreenLengthAfterSpace(hkl, keys, out _) < 0)
        {
            _prevLang = fixer.IsWord(typed, cur) ? cur : null;
            if (!edited) _history.Add(new PrevWord(keys, typed, cur, caps));
            if (_history.Count > 6) _history.RemoveAt(0);
            return false;
        }
        if (IsExcluded(cfg, hwnd)) { _history.Clear(); return false; }
        if (field is { IsCompletedSuccessfully: true, Result: false } && hwnd == _noField.hwnd && Environment.TickCount64 - _noField.ticks < 30000 &&
            !(_stickyYes == hwnd && _passwordHwnd != hwnd))
        {
            Log.Write("auto switch: skipped a word, not a text field (asked a moment ago)");
            _prevLang = null; _history.Clear(); return false; // a window without text fields: a game
        }

        // From here the space is held back and so is anything typed next, until the word is fixed (or not):
        // the hook never waits, and keys typed meanwhile can't land in the middle of the fix.
        _queue = new(); _queueStart = Environment.TickCount64; _queueLang = cur; _queueHwnd = hwnd;
        _busy = true;
        _screen = KeyMap.ScreenLengthAfterSpace(hkl, keys, out _deadEnd);
        _ui.Post(_ => _ = FinishAsync(field, hwnd, hkl, cur, keys, typed, result.Value, cfg, fixer, edited), null);
        // A word ending on a dead key (` is ё on US-International): the space has to reach the app, which then shows the accent alone.
        return !_deadEnd;
    }

    private int _screen;      // characters of the word on screen once its space is handled
    private bool _deadEnd;    // the word ends on a dead key: its space went through and turned into the accent

    private async Task FinishAsync(Task<bool>? field, IntPtr hwnd, IntPtr hkl, string cur, (ushort vk, bool shift)[] keys, string typed,
        (string text, string lang) result, AppConfig cfg, LayoutFixer fixer, bool edited)
    {
        try
        {
            bool fieldOk = await FieldOkAsync(field, hwnd);
            if (fieldOk && (!edited || await StartsAfterBreakAsync(typed))) Switch(hwnd, hkl, cur, keys, typed, result, cfg, fixer);
            else
            {
                Log.Write(fieldOk ? "auto switch: skipped a word typed into the middle of other text" : "auto switch: skipped a word, not a text field");
                _prevLang = null;
                _history.Clear();
                if (!_deadEnd) Native.SendText(" ");
            }
        }
        catch (Exception e) { Log.Write("auto switch: " + e.Message); }
        finally
        {
            _busy = false;
            Native.SendMarker(); // keys held meanwhile follow once it is through
        }
    }

    /// <summary>
    /// After Backspace into text we didn't see typed: is the word right after a space or at the start of the field?
    /// (Then it is a whole word, not the end of a longer one.) Reads the text before the cursor.
    /// </summary>
    private static async Task<bool> StartsAfterBreakAsync(string typed)
    {
        var check = Task.Run(() =>
        {
            try
            {
                string? before = NativeTextBefore(typed.Length + 1);
                if (before == null)
                {
                    var el = System.Windows.Automation.AutomationElement.FocusedElement;
                    if (el == null || !el.TryGetCurrentPattern(System.Windows.Automation.TextPattern.Pattern, out var tpo)) return false;
                    var sel = ((System.Windows.Automation.TextPattern)tpo).GetSelection();
                    if (sel.Length == 0) return false;
                    var r = sel[0].Clone();
                    r.MoveEndpointByRange(System.Windows.Automation.Text.TextPatternRangeEndpoint.Start, r, System.Windows.Automation.Text.TextPatternRangeEndpoint.End);
                    r.MoveEndpointByUnit(System.Windows.Automation.Text.TextPatternRangeEndpoint.Start, System.Windows.Automation.Text.TextUnit.Character, -(typed.Length + 1));
                    before = r.GetText(-1);
                }
                before = before.Replace("\r", "");
                if (Debug) Log.Write($"auto switch: text before the cursor [{before}]");
                if (!before.EndsWith(typed, StringComparison.OrdinalIgnoreCase)) return false; // not what we think was typed
                return before.Length == typed.Length || char.IsWhiteSpace(before[^(typed.Length + 1)]);
            }
            catch { return false; }
        });
        return await Task.WhenAny(check, Task.Delay(400)) == check && check.Result;
    }

    /// <summary>Last characters before the cursor in a classic text box, or null if the focus isn't one.</summary>
    private static string? NativeTextBefore(int count)
    {
        var fg = GetForegroundWindow();
        var info = new GUITHREADINFO { cbSize = Marshal.SizeOf<GUITHREADINFO>() };
        if (!GetGUIThreadInfo(GetWindowThreadProcessId(fg, out _), ref info) || info.hwndFocus == IntPtr.Zero) return null;
        var sb = new System.Text.StringBuilder(64);
        GetClassName(info.hwndFocus, sb, sb.Capacity);
        var cls = sb.ToString();
        if (!cls.Equals("Edit", StringComparison.OrdinalIgnoreCase) && !cls.StartsWith("RichEdit", StringComparison.OrdinalIgnoreCase)) return null;
        if (SendMessageTimeout(info.hwndFocus, 0x000E, IntPtr.Zero, IntPtr.Zero, 2, 200, out var lenP) == IntPtr.Zero) return null; // WM_GETTEXTLENGTH
        int len = (int)lenP;
        if (len > 200000) return null;
        var text = new System.Text.StringBuilder(len + 2);
        if (SendMessageTimeout(info.hwndFocus, 0x000D, (IntPtr)(len + 1), text, 2, 200, out _) == IntPtr.Zero) return null; // WM_GETTEXT
        if (SendMessageTimeout(info.hwndFocus, 0x00B0, IntPtr.Zero, IntPtr.Zero, 2, 200, out var sel) == IntPtr.Zero) return null; // EM_GETSEL
        long packed = (long)sel;
        int caret = (int)Math.Max(packed & 0xFFFF, packed >> 16 & 0xFFFF); // end of the selection (some boxes report only the start)
        var s = text.ToString();
        caret = Math.Min(caret, s.Length); // a guess past 65535 chars; fine for chat-sized text
        int from = Math.Max(0, caret - count - 1); // one extra for a \r of a line break
        return s.Substring(from, caret - from).Replace("\r", "") is var t && t.Length > count ? t[^count..] : t;
    }

    [DllImport("user32.dll")] private static extern IntPtr SendMessageTimeout(IntPtr h, uint msg, IntPtr w, IntPtr l, uint flags, uint ms, out IntPtr result);
    [DllImport("user32.dll", CharSet = CharSet.Unicode, EntryPoint = "SendMessageTimeoutW")] private static extern IntPtr SendMessageTimeout(IntPtr h, uint msg, IntPtr w, System.Text.StringBuilder l, uint flags, uint ms, out IntPtr result);

    /// <summary>Only in a real text field (checked when focus moved or the word started), never in a password field.</summary>
    private async Task<bool> FieldOkAsync(Task<bool>? field, IntPtr hwnd)
    {
        static bool Yes(Task<bool>? t) => t is { IsCompletedSuccessfully: true, Result: true };
        field ??= FieldCheckFor(hwnd);
        if (!field.IsCompleted) await Task.WhenAny(field, Task.Delay(400));
        if (!Yes(field) && !(_stickyYes == hwnd && _passwordHwnd != hwnd))
        {
            // Ask once more: the first question turns a browser's accessibility on, and only then it shows its text fields.
            if (field.IsCompleted) field = TextFieldFocusedAsync(hwnd);
            if (!field.IsCompleted) await Task.WhenAny(field, Task.Delay(400));
            if (!Yes(field) && !(_stickyYes == hwnd && _passwordHwnd != hwnd)) { _noField = (hwnd, Environment.TickCount64); return false; }
        }
        return true; // a "yes" now, or still in the text field we saw (a suggestion list took the focus report)
    }

    private void Switch(IntPtr hwnd, IntPtr hkl, string cur, (ushort vk, bool shift)[] keys, string typed, (string text, string lang) result,
        AppConfig cfg, LayoutFixer fixer)
    {
        var (converted, lang) = result;
        _prevLang = lang;
        if (lang != "en") _recentCyr = lang;

        // Words just before it that were left as typed ("z", "ye", "[p" before "делать"): now the language is clear.
        var before = new List<(string typed, string conv, int len)>();
        for (int i = _history.Count - 1; i >= 0 && before.Count < 4; i--)
        {
            var w = _history[i];
            if (w.Lang != cur || KeyMap.ScreenLength(hkl, w.Keys) < 0 || cfg.LiveIgnoreWords.Contains(w.Typed.ToLowerInvariant())) break;
            var conv = KeyMap.Text(w.Keys, lang, w.Caps);
            if (cfg.LiveIgnoreWords.Contains(Core(conv).ToLowerInvariant()) || !fixer.FixBefore(w.Typed, cur, conv, lang)) break;
            before.Insert(0, (w.Typed, conv, KeyMap.ScreenLength(hkl, w.Keys)));
        }
        if (Debug)
            Log.Write($"auto switch: {typed} -> {converted} ({cur}->{lang}), history [{string.Join(" ", _history.Select(h => h.Typed + "/" + h.Lang))}], before {before.Count}");
        _history.Clear();
        string original = string.Concat(before.Select(b => b.typed + " ")) + typed;
        string replaced = string.Concat(before.Select(b => b.conv + " ")) + converted;
        int erase = before.Sum(b => b.len + 1) + _screen; // dead keys can make the screen text shorter
        Native.SendChord(erase, Native.VK_BACK);
        Native.SendText(replaced + " ");
        var target = KeyMap.FindLayout(lang);
        if (target != IntPtr.Zero) PostMessage(hwnd, WM_INPUTLANGCHANGEREQUEST, IntPtr.Zero, target);
        _queueLang = lang; // keys typed meanwhile are typed in the new language
        _last = new LastSwitch(original, replaced, hwnd, hkl, DateTime.Now);
        _keysSinceSwitch = 0;
        _record(Native.ForegroundProcessName(), replaced);
    }

    // ------------------------------------------------------------ keys typed while a word is being fixed
    private List<(ushort vk, bool shift, bool ctrl, bool alt)>? _queue;
    private long _queueStart;
    private string _queueLang = "en";
    private IntPtr _queueHwnd;

    private bool Hold(ushort vk)
    {
        if (vk is 0x10 or 0xA0 or 0xA1 or 0x11 or 0xA2 or 0xA3 or 0x12 or 0xA4 or 0xA5 or 0x14 or 0x5B or 0x5C) return false; // modifiers pass
        _queue!.Add((vk, Down(0x10), Down(0x11), Down(0x12)));
        if (Environment.TickCount64 - _queueStart > 2000) _ui.Post(_ => Replay(final: true), null); // never hold keys for long
        return true;
    }

    /// <summary>Types the held keys after the fix, in its language, and follows them like typed keys.</summary>
    private void Replay(bool final)
    {
        var items = _queue;
        if (items == null) return;
        if (items.Count == 0) { _queue = null; return; }
        _queue = final ? null : new();
        bool caps = (GetKeyState(0x14) & 1) != 0;
        foreach (var (vk, shift, ctrl, alt) in items)
        {
            if (ctrl || alt)
            {
                var chord = new List<ushort>();
                if (ctrl) chord.Add(0x11);
                if (alt) chord.Add(0x12);
                if (shift) chord.Add(0x10);
                chord.Add(vk);
                Native.SendChord(chord.ToArray());
                Reset();
            }
            else if (vk == 0x20) { Native.SendText(" "); Reset(keepLang: true); }
            else if (vk == 0x08) { Native.SendChord(Native.VK_BACK); BackspaceTracked(); }
            else if (KeyMap.IsTyping(vk))
            {
                Native.SendText(KeyMap.Text(new[] { (vk, shift) }, _queueLang, caps));
                if (_keys.Count == 0 && !_dirty) _fieldOk = IsGameWithChat(_queueHwnd) ? Task.FromResult(true) : FieldCheckFor(_queueHwnd);
                _keys.Add((vk, shift));
            }
            else
            {
                Native.SendChord(shift ? new ushort[] { 0x10, vk } : new[] { vk });
                if (vk is 0x0D or 0x1B && IsGameWithChat(_queueHwnd)) _chatOpen = false;
                Reset(keepLang: vk == 0x0D);
            }
        }
        if (!final) Native.SendMarker(); // keys that came in meanwhile follow these
    }

    // ------------------------------------------------------------ Minecraft
    private bool _chatOpen;
    private IntPtr _gameHwnd; private bool _gameIs;

    /// <summary>Minecraft Java Edition (a GLFW window of java/javaw): no text fields to see, but a chat to follow.</summary>
    private bool IsGameWithChat(IntPtr hwnd)
    {
        if (hwnd == _gameHwnd) return _gameIs;
        _gameHwnd = hwnd;
        var sb = new System.Text.StringBuilder(64);
        GetClassName(hwnd, sb, sb.Capacity);
        var app = Native.ForegroundProcessName();
        _gameIs = sb.ToString().StartsWith("GLFW", StringComparison.Ordinal) && app is "javaw.exe" or "java.exe";
        return _gameIs;
    }

    /// <summary>The undo hotkey right after an automatic switch: put the word back as typed.</summary>
    public bool TryUndo()
    {
        var last = _last;
        if (last == null || GetForegroundWindow() != last.Hwnd || _keysSinceSwitch > 0 || DateTime.Now - last.Time > TimeSpan.FromSeconds(30))
            return false;
        _last = null;
        _ui.Post(_ => _ = UndoAsync(last), null);
        return true;
    }

    private async Task UndoAsync(LastSwitch last)
    {
        _busy = true;
        try
        {
            await Native.WaitModifiersReleasedAsync();
            Native.SendChord(last.Converted.Length + 1, Native.VK_BACK);
            Native.SendText(last.Original + " ");
            PostMessage(last.Hwnd, WM_INPUTLANGCHANGEREQUEST, IntPtr.Zero, last.OriginalLayout);
            var cfg = _config();
            var word = last.Original.Split(' ').Last().ToLowerInvariant(); // the word that decided
            if (!cfg.LiveIgnoreWords.Contains(word))
            {
                cfg.LiveIgnoreWords.Add(word); // don't switch this word again
                try { cfg.Save(); } catch (Exception e) { Log.Write("save: " + e.Message); }
            }
        }
        finally { _busy = false; }
    }

    // ------------------------------------------------------------ where it may work
    private string _exHwndApp = "";
    /// <summary>The program typed in last (for the tray's "not in this program").</summary>
    public volatile string LastApp = "";

    private static string Core(string word) => word.Trim(',', '.', '?', '!', ':', ';', '"', '\'', '(', ')');
    private IntPtr _exHwnd;

    private bool IsExcluded(AppConfig cfg, IntPtr hwnd)
    {
        if (hwnd != _exHwnd) { _exHwnd = hwnd; _exHwndApp = Native.ForegroundProcessName(); }
        var app = _exHwndApp;
        return app.Length == 0 || cfg.ExcludedApps.Concat(cfg.LiveExcludedApps).Any(a =>
            string.Equals(a.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) ? a : a + ".exe", app, StringComparison.OrdinalIgnoreCase));
    }

    private (IntPtr hwnd, long ticks) _noField;
    private Task<bool>? _focusCheck;  // result for the control that has focus now
    private IntPtr _focusCheckHwnd;
    private int _focusSerial, _focusCheckSerial;

    private void OnFocusEvent(IntPtr hook, uint ev, IntPtr hwnd, int obj, int child, uint thread, uint time)
    {
        _focusSerial++;
        KickFocusCheck();
    }

    /// <summary>Checks the focused control in the background; one check at a time, the latest focus wins.</summary>
    private void KickFocusCheck()
    {
        if (_focusCheck is { IsCompleted: false }) return; // it re-checks when done if focus moved meanwhile
        int serial = _focusSerial;
        var hwnd = GetForegroundWindow();
        _focusCheckSerial = serial;
        _focusCheckHwnd = hwnd;
        _focusCheck = TextFieldFocusedAsync(hwnd);
        _focusCheck.ContinueWith(_ => _ui.Post(__ => { if (_focusSerial != serial) KickFocusCheck(); }, null), TaskScheduler.Default);
    }

    private Task<bool> FieldCheckFor(IntPtr hwnd)
    {
        // A "no" is checked again: a browser answers its first UI Automation call before its page is ready to be read.
        if (_focusCheck != null && _focusCheckSerial == _focusSerial && _focusCheckHwnd == hwnd &&
            _focusCheck is not { IsCompletedSuccessfully: true, Result: false }) return _focusCheck;
        return TextFieldFocusedAsync(hwnd);
    }

    /// <summary>Focused control is an editable text field and not a password box. Games and other windows: no.</summary>
    // Search boxes with suggestions (Discord, Spotify…) report the highlighted suggestion as focused while you type.
    // So a window where a text field was seen stays "typing in a text field" until a click, Tab, Esc, a shortcut
    // or another window, unless a password field shows up.
    private volatile IntPtr _stickyYes, _passwordHwnd;

    private void Remember(IntPtr hwnd, bool ok, bool password)
    {
        if (password) { _passwordHwnd = hwnd; _stickyYes = IntPtr.Zero; }
        else if (ok)
        {
            _stickyYes = hwnd;
            if (_passwordHwnd == hwnd) _passwordHwnd = IntPtr.Zero;
            if (_noField.hwnd == hwnd) _noField = default; // it does have text fields after all
        }
    }

    private Task<bool> TextFieldFocusedAsync(IntPtr hwnd)
    {
        // Classic Windows text boxes (Notepad, dialogs): UI Automation in .NET shows them only as a "pane", so look at the window itself.
        var native = NativeTextBox(hwnd, out bool nativePassword);
        if (native != null) { Remember(hwnd, native.Value, nativePassword); return Task.FromResult(native.Value); }
        return Task.Run(() =>
        {
            bool ok = false, password = false;
            try
            {
                var el = System.Windows.Automation.AutomationElement.FocusedElement;
                password = el != null && el.Current.IsPassword;
                if (el != null && !password)
                {
                    var type = el.Current.ControlType;
                    ok = type == System.Windows.Automation.ControlType.Edit || type == System.Windows.Automation.ControlType.Document ||
                         el.TryGetCurrentPattern(System.Windows.Automation.TextPattern.Pattern, out _);
                    if (ok && el.TryGetCurrentPattern(System.Windows.Automation.ValuePattern.Pattern, out var vp) &&
                        ((System.Windows.Automation.ValuePattern)vp).Current.IsReadOnly && type == System.Windows.Automation.ControlType.Edit)
                        ok = false;
                }
            }
            catch { ok = false; }
            Remember(hwnd, ok, password);
            return ok;
        });
    }

    /// <summary>True/false for a focused classic Edit / RichEdit / Scintilla box, null for anything else.</summary>
    private static bool? NativeTextBox(IntPtr foreground, out bool password)
    {
        password = false;
        var info = new GUITHREADINFO { cbSize = Marshal.SizeOf<GUITHREADINFO>() };
        if (!GetGUIThreadInfo(GetWindowThreadProcessId(foreground, out _), ref info) || info.hwndFocus == IntPtr.Zero) return null;
        var sb = new System.Text.StringBuilder(64);
        GetClassName(info.hwndFocus, sb, sb.Capacity);
        var cls = sb.ToString();
        bool edit = cls.Equals("Edit", StringComparison.OrdinalIgnoreCase);
        if (!edit && !cls.StartsWith("RichEdit", StringComparison.OrdinalIgnoreCase) && !cls.StartsWith("RICHEDIT", StringComparison.Ordinal) &&
            !cls.Equals("Scintilla", StringComparison.Ordinal)) return null;
        long style = GetWindowLongPtr(info.hwndFocus, -16).ToInt64();
        if ((style & 0x0800) != 0) return false;            // ES_READONLY
        if (edit && (style & 0x0020) != 0) { password = true; return false; } // ES_PASSWORD
        return true;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct RECT { public int l, t, r, b; }
    [StructLayout(LayoutKind.Sequential)]
    private struct GUITHREADINFO { public int cbSize, flags; public IntPtr hwndActive, hwndFocus, hwndCapture, hwndMenuOwner, hwndMoveSize, hwndCaret; public RECT rcCaret; }
    [DllImport("user32.dll")] private static extern bool GetGUIThreadInfo(uint thread, ref GUITHREADINFO info);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int GetClassName(IntPtr hwnd, System.Text.StringBuilder name, int max);
    [DllImport("user32.dll", EntryPoint = "GetWindowLongPtrW")] private static extern IntPtr GetWindowLongPtr(IntPtr hwnd, int index);

    // ------------------------------------------------------------ Win32
    private delegate IntPtr HookProc(int code, IntPtr wParam, IntPtr lParam);
    private delegate void WinEventProc(IntPtr hook, uint ev, IntPtr hwnd, int obj, int child, uint thread, uint time);
    private const uint EVENT_SYSTEM_FOREGROUND = 0x0003, EVENT_OBJECT_FOCUS = 0x8005, WINEVENT_OUTOFCONTEXT = 0, WINEVENT_SKIPOWNPROCESS = 2;
    [DllImport("user32.dll")] private static extern IntPtr SetWinEventHook(uint min, uint max, IntPtr mod, WinEventProc proc, uint pid, uint thread, uint flags);
    [DllImport("user32.dll")] private static extern bool UnhookWinEvent(IntPtr hook);

    [StructLayout(LayoutKind.Sequential)]
    private struct KBDLLHOOKSTRUCT { public uint vkCode, scanCode, flags, time; public IntPtr dwExtraInfo; }

    private const int WH_KEYBOARD_LL = 13, WH_MOUSE_LL = 14;
    private const int WM_KEYDOWN = 0x100, WM_SYSKEYDOWN = 0x104, WM_LBUTTONDOWN = 0x201, WM_RBUTTONDOWN = 0x204, WM_MBUTTONDOWN = 0x207;
    private const uint LLKHF_INJECTED = 0x10, WM_INPUTLANGCHANGEREQUEST = 0x50;

    [DllImport("user32.dll", SetLastError = true)] private static extern IntPtr SetWindowsHookEx(int id, HookProc proc, IntPtr mod, uint thread);
    [DllImport("user32.dll")] private static extern bool UnhookWindowsHookEx(IntPtr hook);
    [DllImport("user32.dll")] private static extern IntPtr CallNextHookEx(IntPtr hook, int code, IntPtr w, IntPtr l);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] private static extern IntPtr GetModuleHandle(string? name);
    [DllImport("user32.dll")] private static extern short GetAsyncKeyState(int vk);
    [DllImport("user32.dll")] private static extern short GetKeyState(int vk);
    [DllImport("user32.dll")] private static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(IntPtr hwnd, out uint pid);
    [DllImport("user32.dll")] private static extern IntPtr GetKeyboardLayout(uint thread);
    [DllImport("user32.dll")] private static extern bool PostMessage(IntPtr hwnd, uint msg, IntPtr w, IntPtr l);
}

/// <summary>What each key types in the US, Russian and Ukrainian layouts (by virtual-key code, so it works in any layout).</summary>
internal static class KeyMap
{
    // Key order: Q..P [ ] A..L ; ' Z..M , . / ` \
    private static readonly ushort[] Vks =
    {
        0x51, 0x57, 0x45, 0x52, 0x54, 0x59, 0x55, 0x49, 0x4F, 0x50, 0xDB, 0xDD,
        0x41, 0x53, 0x44, 0x46, 0x47, 0x48, 0x4A, 0x4B, 0x4C, 0xBA, 0xDE,
        0x5A, 0x58, 0x43, 0x56, 0x42, 0x4E, 0x4D, 0xBC, 0xBE, 0xBF, 0xC0, 0xDC,
    };
    private const string EnLo = "qwertyuiop[]asdfghjkl;'zxcvbnm,./`\\", EnUp = "QWERTYUIOP{}ASDFGHJKL:\"ZXCVBNM<>?~|";
    private const string RuLo = "йцукенгшщзхъфывапролджэячсмитьбю.ё\\", RuUp = "ЙЦУКЕНГШЩЗХЪФЫВАПРОЛДЖЭЯЧСМИТЬБЮ,Ё/";
    private const string UaLo = "йцукенгшщзхїфівапролджєячсмитьбю.'ґ", UaUp = "ЙЦУКЕНГШЩЗХЇФІВАПРОЛДЖЄЯЧСМИТЬБЮ,₴Ґ";
    private const string Digits = "1234567890-=";
    private static readonly ushort[] DigitVks = { 0x31, 0x32, 0x33, 0x34, 0x35, 0x36, 0x37, 0x38, 0x39, 0x30, 0xBD, 0xBB };
    private const string EnDigitsUp = "!@#$%^&*()_+", CyrDigitsUp = "!\"№;%:?*()_+";

    public static bool IsTyping(ushort vk) => Array.IndexOf(Vks, vk) >= 0 || Array.IndexOf(DigitVks, vk) >= 0;

    [DllImport("user32.dll")] private static extern uint MapVirtualKeyEx(uint code, uint type, IntPtr hkl);

    /// <summary>
    /// How many characters these keys put on screen. Layouts like US-International have dead keys (' " ` ~ ^):
    /// ' then e is one "é", ' then n is "'n". -1 when the word ends on a dead key (the space would be eaten).
    /// </summary>
    public static int ScreenLength(IntPtr hkl, (ushort vk, bool shift)[] keys)
    {
        int n = 0;
        for (int i = 0; i < keys.Length; i++)
        {
            uint ch = MapVirtualKeyEx(keys[i].vk, 2, hkl);
            if ((ch & 0x80000000) == 0) { n++; continue; }
            if (i == keys.Length - 1) return -1;
            var next = Text(new[] { keys[i + 1] }, "en", false).ToLowerInvariant();
            string combines = (keys[i].vk, keys[i].shift) switch
            {
                (0xDE, false) => "aeiouyc", // ' → á é í ó ú ý ç
                (0xDE, true) => "aeiouy",   // " → ä ë ï ö ü ÿ
                (0xC0, false) => "aeiou",   // ` → à è ì ò ù
                (0xC0, true) => "aon",      // ~ → ã õ ñ
                (0x36, true) => "aeiou",    // ^ → â ê î ô û
                _ => "",
            };
            bool same = keys[i + 1].vk == keys[i].vk && keys[i + 1].shift == keys[i].shift; // '' → '
            n += next.Length == 1 && combines.Contains(next[0]) || same ? 1 : 2;
            i++; // the next key is used up
        }
        return n;
    }

    /// <summary>
    /// Characters on screen after the word's space: a word ending on a dead key (US-International ` ' " ~ ^)
    /// shows the accent itself once the space is pressed, and the space is used up.
    /// </summary>
    public static int ScreenLengthAfterSpace(IntPtr hkl, (ushort vk, bool shift)[] keys, out bool deadEnd)
    {
        int n = ScreenLength(hkl, keys);
        deadEnd = n < 0;
        if (!deadEnd) return n;
        int rest = keys.Length > 1 ? ScreenLength(hkl, keys[..^1]) : 0;
        return rest < 0 ? -1 : rest + 1;
    }

    public static string Text((ushort vk, bool shift)[] keys, string lang, bool caps)
    {
        var (lo, up) = lang switch { "ru" => (RuLo, RuUp), "uk" => (UaLo, UaUp), _ => (EnLo, EnUp) };
        var sb = new System.Text.StringBuilder(keys.Length);
        foreach (var (vk, shift) in keys)
        {
            int i = Array.IndexOf(Vks, vk);
            if (i >= 0)
            {
                bool upper = shift;
                if (caps && char.IsLetter(lo[i])) upper = !upper; // Caps Lock flips letters only
                sb.Append(upper ? up[i] : lo[i]);
                continue;
            }
            int d = Array.IndexOf(DigitVks, vk);
            if (d >= 0) sb.Append(shift ? (lang == "en" ? EnDigitsUp : CyrDigitsUp)[d] : Digits[d]);
        }
        return sb.ToString();
    }

    public static string? LangOf(IntPtr hkl) => ((long)hkl & 0x3FF) switch { 0x09 => "en", 0x19 => "ru", 0x22 => "uk", _ => null };

    [DllImport("user32.dll")] private static extern int GetKeyboardLayoutList(int n, IntPtr[]? list);

    /// <summary>Installed keyboard layouts of Windows (Shift+Alt list).</summary>
    public static IntPtr[] Installed()
    {
        int n = GetKeyboardLayoutList(0, null);
        var list = new IntPtr[Math.Max(n, 0)];
        if (n > 0) GetKeyboardLayoutList(n, list);
        return list;
    }

    public static IntPtr FindLayout(string lang) => Installed().FirstOrDefault(h => LangOf(h) == lang);

    /// <summary>Languages of the installed layouts, e.g. ["ru", "en"].</summary>
    public static List<string> InstalledLanguages() => Installed().Select(LangOf).Where(l => l != null).Distinct().ToList()!;
}
