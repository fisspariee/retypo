using System;
using System.Linq;
using Retypo;

/// <summary>Offline checks of the while-typing layout switch: keys typed in one layout, decision after the space.</summary>
internal static class LiveTests
{
    private const string Us = "qwertyuiop[]asdfghjkl;'zxcvbnm,./`";
    private static readonly ushort[] Vk =
    {
        0x51, 0x57, 0x45, 0x52, 0x54, 0x59, 0x55, 0x49, 0x4F, 0x50, 0xDB, 0xDD,
        0x41, 0x53, 0x44, 0x46, 0x47, 0x48, 0x4A, 0x4B, 0x4C, 0xBA, 0xDE,
        0x5A, 0x58, 0x43, 0x56, 0x42, 0x4E, 0x4D, 0xBC, 0xBE, 0xBF, 0xC0,
    };
    private const string UsUp = "QWERTYUIOP{}ASDFGHJKL:\"ZXCVBNM<>?~";

    private static (ushort, bool)[] KeysOf(string us) => us.Select(c =>
    {
        int i = Us.IndexOf(c);
        if (i >= 0) return (Vk[i], false);
        i = UsUp.IndexOf(c);
        return (Vk[i], true);
    }).ToArray();

    public static int Run()
    {
        var fixer = LayoutFixer.CreateAsync(new[] { "ru", "uk", "en" }).GetAwaiter().GetResult();
        // (keys as on a US keyboard, layout that was on, previous word's language, expected result or null)
        var cases = new (string keys, string layout, string? prev, string? expect)[]
        {
            ("dct", "en", null, "все"), ("dc`", "en", null, "всё"), ("dc`", "en", "ru", "всё"), ("vj`", "en", null, "моё"), ("it's", "en", null, null), ("don't", "en", null, null), ("I'm", "en", null, null), ("dct", "en", "ru", "все"), ("nj", "en", null, null), ("dfc", "en", null, "вас"), ("jy", "en", null, null),
            ("ghbdtn", "en", null, "привет"), ("Ghbdtn", "en", null, "Привет"), ("rfr", "en", "ru", "как"),
            ("ltkf", "en", null, "дела"), ("lj,hsq", "en", null, "добрый"), ("ghbdtn?", "en", null, "привет,"),
            ("yf", "en", "ru", "на"), ("yf", "en", null, null), ("z", "en", null, null),
            ("hello", "en", null, null), ("bro", "en", null, null), ("is", "en", null, null), ("wasd", "en", null, null),
            ("lol", "en", null, null), ("Kubernetes", "en", null, null), ("ok", "en", null, null), ("gg", "en", null, null),
            ("hello", "ru", null, "hello"), ("ghbdtn", "ru", null, null), ("ghbdsn", "en", null, "привіт"),
            ("ckjdj", "en", null, "слово"), ("vfvf", "en", null, "мама"), ("ntcn", "en", null, "тест"),
            ("cgfcb,j", "en", null, "спасибо"), ("rjulf", "en", null, "когда"), ("ds", "en", "ru", null),
            ("ckfdf", "en", null, "слава"), ("ghtdtn", "en", null, null), ("is", "en", "ru", null), ("at", "en", "ru", null), ("if", "en", "ru", null), ("he", "en", "ru", null), ("Ok", "en", "ru", null),
            ("z", "en", "ru", "я"), ("b", "en", "ru", "и"), ("i", "ru", "en", "i"), ("x", "en", "ru", null),
        };
        int bad = 0;
        foreach (var (keys, layout, prev, expect) in cases)
        {
            var k = KeysOf(keys);
            var typed = KeyMap.Text(k, layout, false);
            var cands = new[] { "ru", "uk", "en" }.Where(l => l != layout && (l == "en") != (layout == "en")).Select(l => (KeyMap.Text(k, l, false), l));
            var r = fixer.FixLive(typed, layout, cands, prev);
            var got = r?.text;
            bool ok = got == expect;
            if (!ok) bad++;
            Console.WriteLine($"[{(ok ? "OK" : "FAIL")}] {typed} ({layout}, prev {prev ?? "-"}) -> {got ?? "keep"}{(ok ? "" : $", expected {expect ?? "keep"}")}");
        }
        // Words before a switched word: (keys, layout, target language, expected)
        var before = new (string keys, string layout, string to, bool expect)[]
        {
            ("ye", "en", "ru", true), ("z", "en", "ru", true), ("[p", "en", "ru", true), ("xt", "en", "ru", true),
            ("oj", "en", "uk", true), ("nb", "en", "uk", true), ("ghtdtn", "en", "ru", true), ("e", "en", "ru", true),
            ("ok", "en", "ru", false), ("i", "en", "ru", false), ("hello", "en", "ru", false), ("a", "en", "ru", false),
            ("I", "en", "ru", false), ("send", "en", "ru", false),
        };
        foreach (var (keys, layout, to, expect) in before)
        {
            var k = KeysOf(keys);
            var typed = KeyMap.Text(k, layout, false);
            var conv = KeyMap.Text(k, to, false);
            bool got = fixer.FixBefore(typed, layout, conv, to);
            if (got != expect) bad++;
            Console.WriteLine($"[{(got == expect ? "OK" : "FAIL")}] before: {typed} -> {conv}: {(got ? "switch" : "keep")}");
        }
        Console.WriteLine($"live: {cases.Length + before.Length - bad} passed, {bad} failed");
        return bad;
    }
}
