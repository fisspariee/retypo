using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;

namespace Retypo;

/// <summary>
/// Interface language: Russian, Ukrainian or English. The texts in the code are Russian;
/// strings.tsv (embedded) has the Ukrainian and English versions of each one.
/// </summary>
public static class L
{
    public const string Ru = "ru", Uk = "uk", En = "en";
    private static Dictionary<string, string[]>? _table;

    /// <summary>Current language: "ru", "uk" or "en".</summary>
    public static string Lang { get; private set; } = Ru;

    public static CultureInfo Culture => CultureInfo.GetCultureInfo(Lang == Uk ? "uk-UA" : Lang == En ? "en-US" : "ru-RU");

    /// <summary>The language Windows is shown in, mapped to one of ours.</summary>
    public static string WindowsLanguage()
    {
        var name = CultureInfo.CurrentUICulture.TwoLetterISOLanguageName;
        return name == "uk" ? Uk : name is "ru" or "be" or "kk" ? Ru : En;
    }

    /// <summary>"" or anything unknown means "like Windows".</summary>
    public static string Normalize(string? lang) => lang == Ru || lang == Uk || lang == En ? lang! : WindowsLanguage();

    public static void Set(string? lang)
    {
        Lang = Normalize(lang);
        CultureInfo.DefaultThreadCurrentUICulture = Culture;
    }

    public static string T(string ru)
    {
        if (Lang == Ru || ru == null) return ru!;
        var table = _table ??= Load();
        return table.TryGetValue(ru, out var v) ? v[Lang == Uk ? 0 : 1] : ru;
    }

    public static string F(string ru, params object?[] args) => string.Format(Culture, T(ru), args);

    /// <summary>
    /// Text with a number in the right plural form. <paramref name="ruForms"/> is "{0} символ|{0} символа|{0} символов"
    /// (one, few, many); strings.tsv gives three forms for Ukrainian and two for English.
    /// </summary>
    public static string P(long n, string ruForms)
    {
        var forms = T(ruForms).Split('|');
        long a = Math.Abs(n);
        int i = Lang == En
            ? (a == 1 ? 0 : 1)
            : a % 10 == 1 && a % 100 != 11 ? 0 : a % 10 is >= 2 and <= 4 && a % 100 is < 12 or > 14 ? 1 : 2;
        return string.Format(Culture, forms[Math.Min(i, forms.Length - 1)], n);
    }

    /// <summary>Name of a language in that language, for the pickers.</summary>
    public static string NameOf(string lang) => lang == Uk ? "Українська" : lang == En ? "English" : "Русский";

    private static Dictionary<string, string[]> Load()
    {
        var d = new Dictionary<string, string[]>(StringComparer.Ordinal);
        try
        {
            using var s = typeof(L).Assembly.GetManifestResourceStream("strings.tsv");
            if (s == null) return d;
            using var r = new StreamReader(s, Encoding.UTF8);
            string? line;
            while ((line = r.ReadLine()) != null)
            {
                if (line.Length == 0 || line[0] == '#') continue;
                var cols = line.Split('\t');
                if (cols.Length < 3) continue;
                d[Unescape(cols[0])] = new[] { Unescape(cols[1]), Unescape(cols[2]) };
            }
        }
        catch { /* fall back to Russian */ }
        return d;
    }

    private static string Unescape(string s)
    {
        if (s.IndexOf('\\') < 0) return s;
        var sb = new StringBuilder(s.Length);
        for (int i = 0; i < s.Length; i++)
        {
            if (s[i] == '\\' && i + 1 < s.Length)
            {
                char n = s[++i];
                sb.Append(n switch { 'n' => '\n', 'r' => '\r', 't' => '\t', _ => n });
            }
            else sb.Append(s[i]);
        }
        return sb.ToString();
    }
}
