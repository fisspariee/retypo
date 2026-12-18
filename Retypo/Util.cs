using System;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace Retypo;

/// <summary>Appends to retypo.log next to the exe. Never logs the user's text.</summary>
internal static class Log
{
    private static readonly object Lock = new();
    public static string Path => System.IO.Path.Combine(AppConfig.AppDir, "retypo.log");

    public static void Write(string msg)
    {
        try
        {
            lock (Lock)
            {
                var fi = new FileInfo(Path);
                if (fi.Exists && fi.Length > 1_000_000) fi.Delete(); // keep it small
                File.AppendAllText(Path, $"{DateTime.Now:yyyy-MM-dd HH:mm:ss} {msg}{Environment.NewLine}");
            }
        }
        catch { /* logging must never break the app */ }
    }
}

/// <summary>A hotkey like "ctrl+alt+f" parsed into RegisterHotKey modifiers + virtual key.</summary>
internal readonly record struct Hotkey(uint Modifiers, uint Vk)
{
    public static Hotkey Parse(string text)
    {
        uint mods = 0, vk = 0;
        foreach (var raw in text.ToLowerInvariant().Replace(" ", "").Split('+', StringSplitOptions.RemoveEmptyEntries))
        {
            switch (raw)
            {
                case "ctrl" or "control": mods |= Native.MOD_CONTROL; break;
                case "alt": mods |= Native.MOD_ALT; break;
                case "shift": mods |= Native.MOD_SHIFT; break;
                case "win" or "windows": mods |= Native.MOD_WIN; break;
                default: vk = KeyCode(raw); break;
            }
        }
        if (vk == 0) throw new FormatException($"Bad hotkey \"{text}\" (example: ctrl+alt+f)");
        return new Hotkey(mods, vk);
    }

    /// <summary>"ctrl+alt+f" -> "Ctrl+Alt+F".</summary>
    public static string Pretty(string hotkey) =>
        string.Join("+", hotkey.Split('+', StringSplitOptions.RemoveEmptyEntries).Select(k =>
        {
            k = k.Trim();
            return k.Length <= 1 ? k.ToUpperInvariant() : char.ToUpperInvariant(k[0]) + k[1..];
        }));

    private static uint KeyCode(string k)
    {
        // Virtual-key codes for letters/digits don't depend on the active keyboard layout.
        if (k.Length == 1 && k[0] is >= 'a' and <= 'z') return (uint)char.ToUpperInvariant(k[0]);
        if (k.Length == 1 && k[0] is >= '0' and <= '9') return k[0];
        if (k.Length >= 2 && k[0] == 'f' && int.TryParse(k[1..], out int f) && f is >= 1 and <= 24) return (uint)(0x6F + f);
        return k switch
        {
            "space" => 0x20, "enter" => 0x0D, "tab" => 0x09, "esc" or "escape" => 0x1B,
            "insert" or "ins" => 0x2D, "delete" or "del" => 0x2E, "home" => 0x24, "end" => 0x23,
            "pageup" => 0x21, "pagedown" => 0x22, "pause" => 0x13, "scrolllock" => 0x91,
            "`" or "~" => 0xC0, "-" => 0xBD, "=" => 0xBB, "[" => 0xDB, "]" => 0xDD, "\\" => 0xDC,
            ";" => 0xBA, "'" => 0xDE, "," => 0xBC, "." => 0xBE, "/" => 0xBF,
            _ => throw new FormatException($"Unknown key \"{k}\""),
        };
    }
}

/// <summary>Clipboard access with retries (another app may hold it open for a moment).</summary>
internal static class ClipboardHelper
{
    private static T Retry<T>(Func<T> f, T fallback)
    {
        for (int i = 0; i < 10; i++)
        {
            try { return f(); }
            catch (ExternalException) { System.Threading.Thread.Sleep(30); }
            catch (Exception) { return fallback; }
        }
        return fallback;
    }

    /// <summary>Copies every clipboard format we can read, so it can be put back later.</summary>
    public static DataObject? Save() => Retry<DataObject?>(() =>
    {
        var src = Clipboard.GetDataObject();
        if (src == null) return null;
        var copy = new DataObject();
        int n = 0;
        foreach (var f in src.GetFormats(false))
        {
            try
            {
                var d = src.GetData(f, false);
                if (d != null) { copy.SetData(f, false, d); n++; }
            }
            catch { /* some formats can't be copied (e.g. metafiles) */ }
        }
        return n > 0 ? copy : null;
    }, null);

    public static void Restore(DataObject? saved) => Retry(() =>
    {
        if (saved == null) Clipboard.Clear();
        else Clipboard.SetDataObject(saved, true, 5, 50);
        return true;
    }, false);

    public static string GetText() => Retry(() => Clipboard.ContainsText() ? Clipboard.GetText() : "", "");

    public static void SetText(string text) => Retry(() =>
    {
        Clipboard.SetDataObject(new DataObject(DataFormats.UnicodeText, text), true, 5, 50);
        return true;
    }, false);

    /// <summary>Sends Ctrl+C and returns the copied text, or null if the clipboard didn't change.</summary>
    public static async Task<string?> CopySelectionAsync(int timeoutMs = 500)
    {
        uint seq = Native.GetClipboardSequenceNumber();
        Native.SendChord(Native.VK_CONTROL, Native.VK_C);
        for (int waited = 0; waited < timeoutMs; waited += 10)
        {
            await Task.Delay(10);
            if (Native.GetClipboardSequenceNumber() != seq)
            {
                await Task.Delay(30); // let the app finish writing all formats
                return GetText();
            }
        }
        return null;
    }
}
