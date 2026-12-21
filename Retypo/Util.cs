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

    private static readonly string[] JetBrains =
    {
        "idea64.exe", "pycharm64.exe", "rider64.exe", "webstorm64.exe", "clion64.exe", "goland64.exe",
        "phpstorm64.exe", "rubymine64.exe", "datagrip64.exe", "studio64.exe", "fleet.exe",
    };

    /// <summary>
    /// True if Ctrl+C copied the whole current line because nothing was selected (code editors do that).
    /// VS Code marks it with isFromEmptySelection, Visual Studio and Notepad++ (Scintilla) add MSDEVLineSelect.
    /// </summary>
    public static bool IsWholeLineCopy(string process, string text) => Retry(() =>
    {
        var d = Clipboard.GetDataObject();
        if (d == null) return false;
        var formats = d.GetFormats(false);
        if (formats.Contains("MSDEVLineSelect") || formats.Contains("VisualStudioEditorOperationsLineCutCopyClipboardTag"))
            return true;
        foreach (var f in formats)
        {
            // VS Code (Electron) keeps its metadata inside Chromium's custom-data format.
            if (f != "vscode-editor-data" && !f.StartsWith("Chromium Web Custom MIME Data Format", StringComparison.Ordinal)) continue;
            var raw = ReadFormat(d, f);
            if (raw.Contains("isFromEmptySelection\":true", StringComparison.Ordinal)) return true;
        }
        // JetBrains IDEs: no marker, but a single line ending with a line break.
        return Array.IndexOf(JetBrains, process.ToLowerInvariant()) >= 0
               && text.EndsWith('\n') && text.TrimEnd('\r', '\n').IndexOf('\n') < 0;
    }, false);

    private static string ReadFormat(IDataObject d, string format)
    {
        try
        {
            var data = d.GetData(format, false);
            if (data is string s) return s;
            if (data is MemoryStream ms)
            {
                var bytes = ms.ToArray();
                // Chromium stores UTF-16 strings; VS Code's own format is UTF-8 JSON.
                return System.Text.Encoding.Unicode.GetString(bytes) + System.Text.Encoding.UTF8.GetString(bytes);
            }
        }
        catch { /* unreadable format */ }
        return "";
    }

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

/// <summary>Word-level diff for the "Проверка" page: which words of the new text are not in the old one.</summary>
internal static class TextDiff
{
    private static readonly System.Text.RegularExpressions.Regex Word = new(@"\S+", System.Text.RegularExpressions.RegexOptions.Compiled);

    /// <summary>Start and length (in <paramref name="after"/>) of every word that is new or changed.</summary>
    public static System.Collections.Generic.List<(int start, int length)> ChangedWords(string before, string after)
    {
        var a = Word.Matches(before).Select(m => m.Value).ToArray();
        var b = Word.Matches(after).Cast<System.Text.RegularExpressions.Match>().ToArray();
        int n = a.Length, m = b.Length;
        // Longest common subsequence of words; whatever of `after` is outside it has changed.
        var len = new int[n + 1, m + 1];
        for (int i = n - 1; i >= 0; i--)
            for (int j = m - 1; j >= 0; j--)
                len[i, j] = a[i] == b[j].Value ? len[i + 1, j + 1] + 1 : Math.Max(len[i + 1, j], len[i, j + 1]);
        var changed = new System.Collections.Generic.List<(int, int)>();
        int x = 0, y = 0;
        while (y < m)
        {
            if (x < n && a[x] == b[y].Value) { x++; y++; }
            else if (x < n && len[x + 1, y] >= len[x, y + 1]) x++;
            else { changed.Add((b[y].Index, b[y].Length)); y++; }
        }
        return changed;
    }
}
