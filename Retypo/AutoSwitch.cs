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
    private sealed record LastSwitch(string Original, string Converted, IntPtr Hwnd, IntPtr OriginalLayout, DateTime Time);

    private readonly Func<AppConfig> _config;
    private readonly Func<LayoutFixer?> _fixer;
    private readonly Func<bool> _enabled;
    private readonly Action<string, string> _record; // (app, word) for stats; the word itself isn't stored
    private SynchronizationContext _ui = null!; // the hook thread's own message loop
    private readonly HookProc _keyProc, _mouseProc; // keep the delegates alive while the hooks exist
    private IntPtr _keyHook, _mouseHook;

    private readonly List<(ushort vk, bool shift)> _keys = new();
    private bool _dirty;            // the word was edited in a way we can't follow (backspace into the previous word, digits…)
    private IntPtr _hwnd;
    private string? _prevLang;      // language of the previous word, for 2-letter words like "yf" (на)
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
            ready.Set();
            System.Windows.Forms.Application.Run();
            if (_keyHook != IntPtr.Zero) UnhookWindowsHookEx(_keyHook);
            if (_mouseHook != IntPtr.Zero) UnhookWindowsHookEx(_mouseHook);
            _keyHook = _mouseHook = IntPtr.Zero;
        }) { IsBackground = true, Name = "Retypo typing hook" };
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        ready.Wait(5000);
    }

    public void Dispose() => _ui?.Post(_ => System.Windows.Forms.Application.ExitThread(), null);

    private void Reset(bool keepLang = false)
    {
        _keys.Clear();
        _dirty = false;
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
        }
        return CallNextHookEx(IntPtr.Zero, code, wParam, lParam);
    }

    private IntPtr KeyboardHook(int code, IntPtr wParam, IntPtr lParam)
    {
        if (code >= 0 && (int)wParam is WM_KEYDOWN or WM_SYSKEYDOWN)
        {
            var k = Marshal.PtrToStructure<KBDLLHOOKSTRUCT>(lParam);
            try
            {
                if ((k.flags & LLKHF_INJECTED) == 0 && OnKey((ushort)k.vkCode))
                    return (IntPtr)1; // swallow the space: it is typed again after the fixed word
            }
            catch (Exception e) { Log.Write("auto switch: " + e.Message); Reset(); }
        }
        return CallNextHookEx(IntPtr.Zero, code, wParam, lParam);
    }

    private static bool Down(int vk) => (GetAsyncKeyState(vk) & 0x8000) != 0;

    /// <summary>Returns true to swallow the key.</summary>
    private bool OnKey(ushort vk)
    {
        if (vk is 0x10 or 0xA0 or 0xA1 or 0x11 or 0xA2 or 0xA3 or 0x12 or 0xA4 or 0xA5 or 0x14) return false; // modifiers, Caps Lock
        var cfg = _config();
        if (!cfg.LiveLayoutFix || !_enabled() || _busy) { Reset(); return false; }

        var hwnd = GetForegroundWindow();
        if (hwnd != _hwnd) { Reset(); _hwnd = hwnd; _last = null; }

        if (Down(0x11) || Down(0x12) || Down(0x5B) || Down(0x5C)) { Reset(); _last = null; return false; } // shortcuts
        _keysSinceSwitch++;

        if (vk == 0x20) return OnSpace(cfg, hwnd);
        if (vk == 0x08) // Backspace
        {
            if (_keys.Count > 0) _keys.RemoveAt(_keys.Count - 1);
            else _dirty = true; // now editing the previous word
            return false;
        }
        if (vk == 0x0D) { Reset(keepLang: true); return false; } // Enter: new line, same language
        if (!KeyMap.IsTyping(vk)) { Reset(); return false; }        // arrows, Home, Tab, F-keys…

        if (_keys.Count == 0 && !_dirty) _fieldOk = TextFieldFocusedAsync(hwnd);
        if (_keys.Count >= 40) _dirty = true; // not a word
        _keys.Add((vk, Down(0x10)));
        return false;
    }

    private bool OnSpace(AppConfig cfg, IntPtr hwnd)
    {
        if (_keys.Count == 0 || _dirty) { Reset(keepLang: true); return false; }
        var keys = _keys.ToArray();
        var field = _fieldOk;
        Reset(keepLang: true);

        var hkl = GetKeyboardLayout(GetWindowThreadProcessId(hwnd, out _));
        var cur = KeyMap.LangOf(hkl);
        var fixer = _fixer();
        if (cur == null || fixer == null) { _prevLang = null; return false; }

        bool caps = (GetKeyState(0x14) & 1) != 0;
        var typed = KeyMap.Text(keys, cur, caps);
        var targets = cfg.Languages.Where(l => l != cur && (l == "en") != (cur == "en")).ToList(); // only Latin <-> Cyrillic
        var cands = targets.Select(l => (KeyMap.Text(keys, l, caps), l)).ToList();
        var result = cands.Count == 0 ? null : fixer.FixLive(typed, cur, cands, _prevLang);
        if (result == null || cfg.LiveIgnoreWords.Contains(typed.ToLowerInvariant()))
        {
            _prevLang = fixer.IsWord(typed, cur) ? cur : null;
            return false;
        }
        // Only in a real text field (checked when the word started) and never in password fields.
        if (field is not { IsCompletedSuccessfully: true, Result: true }) { _prevLang = null; return false; }
        if (IsExcluded(cfg, hwnd)) return false;

        var (converted, lang) = result.Value;
        _prevLang = lang;
        _busy = true;
        _ui.Post(_ =>
        {
            try
            {
                Native.SendChord(keys.Length, Native.VK_BACK);
                Native.SendText(converted + " ");
                var target = KeyMap.FindLayout(lang);
                if (target != IntPtr.Zero) PostMessage(hwnd, WM_INPUTLANGCHANGEREQUEST, IntPtr.Zero, target);
                _last = new LastSwitch(typed, converted, hwnd, hkl, DateTime.Now);
                _keysSinceSwitch = 0;
                _record(Native.ForegroundProcessName(), converted);
            }
            catch (Exception e) { Log.Write("auto switch: " + e.Message); }
            finally { _busy = false; }
        }, null);
        return true;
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
            var word = last.Original.ToLowerInvariant();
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
    private IntPtr _exHwnd;

    private bool IsExcluded(AppConfig cfg, IntPtr hwnd)
    {
        if (hwnd != _exHwnd) { _exHwnd = hwnd; _exHwndApp = Native.ForegroundProcessName(); }
        var app = _exHwndApp;
        return app.Length == 0 || cfg.ExcludedApps.Any(a =>
            string.Equals(a.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) ? a : a + ".exe", app, StringComparison.OrdinalIgnoreCase));
    }

    private (IntPtr hwnd, long ticks, bool ok) _fieldCache;

    /// <summary>Focused control is an editable text field and not a password box. Games and other windows: no.</summary>
    private Task<bool> TextFieldFocusedAsync(IntPtr hwnd)
    {
        var c = _fieldCache;
        if (c.hwnd == hwnd && Environment.TickCount64 - c.ticks < 1500) return Task.FromResult(c.ok);
        return Task.Run(() =>
        {
            bool ok = false;
            try
            {
                var el = System.Windows.Automation.AutomationElement.FocusedElement;
                if (el != null && !el.Current.IsPassword)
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
            _fieldCache = (hwnd, Environment.TickCount64, ok);
            return ok;
        });
    }

    // ------------------------------------------------------------ Win32
    private delegate IntPtr HookProc(int code, IntPtr wParam, IntPtr lParam);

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
