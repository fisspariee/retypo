// Helper for tools/typing-suite.ps1: presses real keys (like a keyboard) and reads text back through the clipboard.
using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;

public static class TT
{
    [DllImport("user32.dll")] static extern void keybd_event(byte vk, byte scan, uint flags, UIntPtr extra);
    [DllImport("user32.dll")] public static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] public static extern bool SetForegroundWindow(IntPtr h);
    [DllImport("user32.dll")] public static extern bool ShowWindow(IntPtr h, int cmd);
    [DllImport("user32.dll")] static extern bool PostMessage(IntPtr h, uint m, IntPtr w, IntPtr l);
    [DllImport("user32.dll")] public static extern IntPtr LoadKeyboardLayout(string id, uint flags);
    [DllImport("user32.dll")] static extern short VkKeyScanEx(char c, IntPtr hkl);
    [DllImport("user32.dll")] static extern uint MapVirtualKey(uint code, uint type);
    [DllImport("user32.dll")] static extern IntPtr GetKeyboardLayout(uint t);
    [DllImport("user32.dll")] public static extern uint GetWindowThreadProcessId(IntPtr h, out uint p);
    [DllImport("user32.dll")] static extern int GetKeyboardLayoutList(int n, IntPtr[] list);
    [DllImport("user32.dll")] static extern bool AttachThreadInput(uint a, uint b, bool attach);
    [DllImport("kernel32.dll")] static extern uint GetCurrentThreadId();
    [DllImport("user32.dll")] static extern void SwitchToThisWindow(IntPtr h, bool alt);

    private delegate bool EnumProc(IntPtr h, IntPtr l);
    [DllImport("user32.dll")] private static extern bool EnumWindows(EnumProc f, IntPtr l);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int GetWindowText(IntPtr h, System.Text.StringBuilder s, int n);
    [DllImport("user32.dll")] private static extern bool IsWindowVisible(IntPtr h);

    /// <summary>A visible top-level window whose title starts with this text (any process, any of its windows).</summary>
    public static IntPtr FindByTitle(string prefix)
    {
        IntPtr found = IntPtr.Zero;
        EnumWindows((h, l) =>
        {
            if (!IsWindowVisible(h)) return true;
            var sb = new System.Text.StringBuilder(256);
            GetWindowText(h, sb, 256);
            if (sb.ToString().StartsWith(prefix, StringComparison.Ordinal)) { found = h; return false; }
            return true;
        }, IntPtr.Zero);
        return found;
    }

    public static IntPtr Hkl(string lang)
    {
        int want = lang == "ru" ? 0x419 : lang == "uk" ? 0x422 : 0x409;
        var list = new IntPtr[16];
        int n = GetKeyboardLayoutList(16, list);
        // "en-intl": an English layout that isn't plain US (US-International with dead keys); "en": plain US first.
        for (int pass = 0; pass < 2; pass++)
            for (int i = 0; i < n; i++)
            {
                long h = list[i].ToInt64();
                if ((h & 0xFFFF) != want) continue;
                bool plain = ((h >> 16) & 0xFFFF) == want;
                if (lang == "en-intl" ? !plain : pass == 1 || plain) return list[i];
            }
        return IntPtr.Zero;
    }

    // A plain US layout for key positions (the user's English layout may be US-International with dead keys).
    static readonly IntPtr Us = LoadKeyboardLayout("00000409", 0);

    public static string LayoutOf(IntPtr h)
    {
        uint pid;
        long l = GetKeyboardLayout(GetWindowThreadProcessId(h, out pid)).ToInt64() & 0xFFFF;
        return l == 0x419 ? "ru" : l == 0x422 ? "uk" : l == 0x409 ? "en" : l.ToString("X");
    }

    public static void SetLayout(IntPtr h, string lang)
    {
        PostMessage(h, 0x50, IntPtr.Zero, Hkl(lang));
        Thread.Sleep(300);
    }

    public static bool Focus(IntPtr h)
    {
        ShowWindow(h, 9);
        uint pid;
        uint target = GetWindowThreadProcessId(h, out pid), me = GetCurrentThreadId();
        AttachThreadInput(me, target, true);
        SetForegroundWindow(h);
        AttachThreadInput(me, target, false);
        if (GetForegroundWindow() != h) SwitchToThisWindow(h, true);
        Thread.Sleep(300);
        return GetForegroundWindow() == h;
    }

    static void Key(byte vk, bool up)
    {
        byte sc = (byte)MapVirtualKey(vk, 0);
        bool ext = vk >= 0x21 && vk <= 0x2E;
        keybd_event(vk, sc, (up ? 2u : 0u) | (ext ? 1u : 0u), UIntPtr.Zero);
    }

    public static void Press(params byte[] vks)
    {
        foreach (var v in vks) { Key(v, false); Thread.Sleep(15); }
        for (int i = vks.Length - 1; i >= 0; i--) { Key(vks[i], true); Thread.Sleep(15); }
        Thread.Sleep(60);
    }

    /// <summary>The key (vk, shift) a person presses for this character when thinking in this language.</summary>
    static bool KeyFor(char ch, string lang, out byte vk, out bool shift)
    {
        var hkl = lang == "en" ? Us : Hkl(lang);
        short r = VkKeyScanEx(ch, hkl);
        if (r == -1 && lang != "en") r = VkKeyScanEx(ch, Us);
        vk = (byte)(r & 0xFF); shift = (r & 0x100) != 0;
        return r != -1 && (r & 0x600) == 0; // no Ctrl/Alt combos
    }

    static string LangOfWord(string w)
    {
        foreach (var c in w)
        {
            if (c >= 'a' && c <= 'z' || c >= 'A' && c <= 'Z') return "en";
            if ("іїєґІЇЄҐ".IndexOf(c) >= 0) return "uk";
        }
        foreach (var c in w) if (c >= 'а' && c <= 'я' || c >= 'А' && c <= 'Я' || c == 'ё' || c == 'Ё') return null; // ru or uk: caller decides
        return "";
    }

    /// <summary>Types each word with the keys of its own language (what a person presses), regardless of the active layout.
    /// Cyrillic words without і/ї/є are typed with <paramref name="cyr"/> ("ru" or "uk"). Returns false if a char had no key.</summary>
    public static string Type(string text, string cyr, int letterMs, int spaceMs)
    {
        var missing = new StringBuilder();
        string lang = "en";
        int i = 0;
        while (i < text.Length)
        {
            if (char.IsLetter(text[i]) || text[i] == '\'')
            {
                int j = i; while (j < text.Length && (char.IsLetter(text[j]) || text[j] == '\'')) j++;
                var w = text.Substring(i, j - i);
                var l = LangOfWord(w);
                lang = l == null ? cyr : l == "" ? lang : l;
            }
            char ch = text[i];
            byte vk; bool shift;
            string keyLang = ch == ' ' ? "en" : (char.IsLetter(ch) || ch == '\'') ? lang : lang; // punctuation: same language as the word
            if (!KeyFor(ch, keyLang, out vk, out shift)) { missing.Append(ch); i++; continue; }
            if (shift) Key(0x10, false);
            Key(vk, false); Thread.Sleep(25); Key(vk, true);
            if (shift) Key(0x10, true);
            Thread.Sleep(ch == ' ' ? spaceMs : letterMs);
            i++;
        }
        return missing.ToString();
    }

    public static string ReadField()
    {
        System.Windows.Forms.Clipboard.Clear();
        Press(0x11, 0x41); // Ctrl+A
        Press(0x11, 0x43); // Ctrl+C
        for (int i = 0; i < 20; i++)
        {
            Thread.Sleep(50);
            try { if (System.Windows.Forms.Clipboard.ContainsText()) return System.Windows.Forms.Clipboard.GetText(); } catch { }
        }
        return "<nothing copied>";
    }

    public static void ClearField()
    {
        Press(0x11, 0x41);
        Press(0x2E); // Delete
        Thread.Sleep(150);
    }

    public static void End() { Press(0x11, 0x23); } // Ctrl+End: cursor after the text
}
