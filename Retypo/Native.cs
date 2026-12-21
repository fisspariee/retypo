using System;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Threading.Tasks;

namespace Retypo;

/// <summary>Win32 calls: hotkeys, synthetic key presses, foreground window.</summary>
internal static class Native
{
    public const int WM_HOTKEY = 0x0312;
    public const uint MOD_ALT = 0x1, MOD_CONTROL = 0x2, MOD_SHIFT = 0x4, MOD_WIN = 0x8, MOD_NOREPEAT = 0x4000;

    public const ushort VK_SHIFT = 0x10, VK_CONTROL = 0x11, VK_MENU = 0x12, VK_LWIN = 0x5B, VK_RWIN = 0x5C;
    public const ushort VK_HOME = 0x24, VK_LEFT = 0x25, VK_C = 0x43, VK_V = 0x56;

    [DllImport("shlwapi.dll", CharSet = CharSet.Unicode)]
    private static extern int StrCmpLogicalW(string a, string b);

    /// <summary>Explorer's order: numbers inside names compare as numbers ("nick2" before "nick10").</summary>
    public static int CompareNatural(string a, string b) => StrCmpLogicalW(a, b);

    [DllImport("user32.dll", SetLastError = true)]
    public static extern bool RegisterHotKey(IntPtr hWnd, int id, uint fsModifiers, uint vk);

    [DllImport("user32.dll", SetLastError = true)]
    public static extern bool UnregisterHotKey(IntPtr hWnd, int id);

    [DllImport("user32.dll")]
    public static extern IntPtr GetForegroundWindow();

    [DllImport("user32.dll")]
    public static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint processId);

    [DllImport("user32.dll")]
    public static extern short GetAsyncKeyState(int vKey);

    [DllImport("user32.dll")]
    public static extern uint GetClipboardSequenceNumber();

    [DllImport("user32.dll", SetLastError = true)]
    private static extern uint SendInput(uint nInputs, INPUT[] pInputs, int cbSize);

    [StructLayout(LayoutKind.Sequential)]
    private struct INPUT { public uint type; public InputUnion U; }

    [StructLayout(LayoutKind.Explicit)]
    private struct InputUnion
    {
        [FieldOffset(0)] public MOUSEINPUT mi;
        [FieldOffset(0)] public KEYBDINPUT ki;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MOUSEINPUT { public int dx, dy; public uint mouseData, dwFlags, time; public IntPtr dwExtraInfo; }

    [StructLayout(LayoutKind.Sequential)]
    private struct KEYBDINPUT { public ushort wVk, wScan; public uint dwFlags, time; public IntPtr dwExtraInfo; }

    private const uint INPUT_KEYBOARD = 1, KEYEVENTF_EXTENDEDKEY = 0x1, KEYEVENTF_KEYUP = 0x2;

    private static bool IsExtended(ushort vk) => vk is >= 0x21 and <= 0x2E; // PgUp..Delete, arrows, Home/End

    private static INPUT Key(ushort vk, bool up) => new()
    {
        type = INPUT_KEYBOARD,
        U = new InputUnion
        {
            ki = new KEYBDINPUT
            {
                wVk = vk,
                dwFlags = (up ? KEYEVENTF_KEYUP : 0) | (IsExtended(vk) ? KEYEVENTF_EXTENDEDKEY : 0),
                dwExtraInfo = OwnInput,
            }
        }
    };

    /// <summary>Press a chord like Ctrl+C: keys down in order, up in reverse. Repeat = how many times.</summary>
    public static void SendChord(int repeat, params ushort[] vks)
    {
        var inputs = new INPUT[vks.Length * 2 * repeat];
        int n = 0;
        for (int r = 0; r < repeat; r++)
        {
            foreach (var vk in vks) inputs[n++] = Key(vk, false);
            for (int i = vks.Length - 1; i >= 0; i--) inputs[n++] = Key(vks[i], true);
        }
        SendInput((uint)inputs.Length, inputs, Marshal.SizeOf<INPUT>());
    }

    public static void SendChord(params ushort[] vks) => SendChord(1, vks);

    private const uint KEYEVENTF_UNICODE = 0x4;

    /// <summary>Types text as Unicode characters: works in any keyboard layout.</summary>
    public static void SendText(string text)
    {
        var inputs = new INPUT[text.Length * 2];
        int n = 0;
        foreach (var ch in text)
        {
            if (ch == '\n' || ch == '\r') continue;
            foreach (var up in new[] { false, true })
                inputs[n++] = new INPUT
                {
                    type = INPUT_KEYBOARD,
                    U = new InputUnion { ki = new KEYBDINPUT { wScan = ch, dwFlags = KEYEVENTF_UNICODE | (up ? KEYEVENTF_KEYUP : 0), dwExtraInfo = OwnInput } },
                };
        }
        if (n > 0) SendInput((uint)n, inputs, Marshal.SizeOf<INPUT>());
    }

    /// <summary>Marks keys Retypo itself sends, so its own typing hook can tell them apart.</summary>
    public static readonly IntPtr OwnInput = (IntPtr)0x52545950;
    /// <summary>An unassigned key sent after Retypo's own typing; its typing hook swallows it and so knows that all of it went through.</summary>
    public static readonly IntPtr OwnMarker = (IntPtr)0x52545951;
    private const ushort VK_MARKER = 0xE8;

    public static void SendMarker()
    {
        var inputs = new INPUT[2];
        for (int i = 0; i < 2; i++)
            inputs[i] = new INPUT { type = INPUT_KEYBOARD, U = new InputUnion { ki = new KEYBDINPUT { wVk = VK_MARKER, dwFlags = i == 1 ? KEYEVENTF_KEYUP : 0, dwExtraInfo = OwnMarker } } };
        SendInput(2, inputs, Marshal.SizeOf<INPUT>());
    }

    public const ushort VK_BACK = 0x08, VK_A = 0x41, VK_RIGHT = 0x27;

    private static bool IsDown(ushort vk) => (GetAsyncKeyState(vk) & 0x8000) != 0;

    /// <summary>The user is still holding Ctrl+Alt from the hotkey: wait until they let go.</summary>
    public static async Task WaitModifiersReleasedAsync(int timeoutMs = 1000)
    {
        ushort[] mods = { VK_CONTROL, VK_MENU, VK_SHIFT, VK_LWIN, VK_RWIN };
        var sw = Stopwatch.StartNew();
        while (sw.ElapsedMilliseconds < timeoutMs)
        {
            if (Array.TrueForAll(mods, m => !IsDown(m))) return;
            await Task.Delay(10);
        }
        // Still held: release them so our Ctrl+C isn't seen as Ctrl+Alt+C.
        var ups = Array.FindAll(mods, IsDown);
        if (ups.Length == 0) return;
        var inputs = Array.ConvertAll(ups, vk => Key(vk, true));
        SendInput((uint)inputs.Length, inputs, Marshal.SizeOf<INPUT>());
    }

    /// <summary>Lower-case exe name of the foreground window's process, e.g. "notepad.exe".</summary>
    public static string ForegroundProcessName()
    {
        try
        {
            var hwnd = GetForegroundWindow();
            if (hwnd == IntPtr.Zero) return "";
            GetWindowThreadProcessId(hwnd, out uint pid);
            using var p = Process.GetProcessById((int)pid);
            return p.ProcessName.ToLowerInvariant() + ".exe";
        }
        catch
        {
            return "";
        }
    }
}
