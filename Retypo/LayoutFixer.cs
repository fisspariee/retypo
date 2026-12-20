using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading.Tasks;

namespace Retypo;

/// <summary>
/// Local keyboard-layout fixer for EN &lt;-&gt; RU / UA.
/// Each whitespace-separated chunk is converted as if typed in the wrong layout;
/// if the result is a common word and the original isn't, it is replaced.
/// </summary>
public sealed class LayoutFixer
{
    // US QWERTY key -> character produced by the same key in the RU / UA layout.
    private const string EnLower = "qwertyuiop[]asdfghjkl;'zxcvbnm,.`";
    private const string RuLower = "йцукенгшщзхъфывапролджэячсмитьбюё";
    private const string UaLower = "йцукенгшщзхїфівапролджєячсмитьбю'";
    private const string EnUpper = "QWERTYUIOP{}ASDFGHJKL:\"ZXCVBNM<>~";
    private const string RuUpper = "ЙЦУКЕНГШЩЗХЪФЫВАПРОЛДЖЭЯЧСМИТЬБЮЁ";
    private const string UaUpper = "ЙЦУКЕНГШЩЗХЇФІВАПРОЛДЖЄЯЧСМИТЬБЮ'";

    private static readonly Dictionary<char, char> EnToRu = Zip(EnLower + EnUpper, RuLower + RuUpper);
    private static readonly Dictionary<char, char> EnToUa = WithExtra(Zip(EnLower + EnUpper, UaLower + UaUpper));
    // Reverse direction maps letters only, so normal punctuation typed in Cyrillic stays.
    private static readonly Dictionary<char, char> CyrToEn = ReverseLetters(EnToRu, EnToUa);

    private static readonly Regex Latin = new("[A-Za-z]", RegexOptions.Compiled);
    private static readonly Regex Cyr = new("[А-Яа-яЁёІіЇїЄєҐґ]", RegexOptions.Compiled);
    private static readonly Regex TrailPunct = new(@"[.,!?;:]+$", RegexOptions.Compiled);
    private static readonly Regex CoreRe = new(@"^[^\w']*(.*?)[^\w']*$", RegexOptions.Compiled | RegexOptions.Singleline);
    private static readonly Regex Ws = new(@"(\s+)", RegexOptions.Compiled);

    // Tunables (zipf scale: 0 = unknown, 3 = uncommon word, 6+ = very common).
    private const double MinScore = 2.0;      // converted word must be at least this common
    private const double MarginLong = 1.0;    // and this much more common than the original
    private const double MarginShort = 0.5;   // short words (<=2 letters) only change with context
    private const double MajorityBonus = 0.5; // prefer the language most of the line went to

    private readonly HashSet<string> _langs;
    private readonly Dictionary<string, WordList> _lists;

    private LayoutFixer(HashSet<string> langs, Dictionary<string, WordList> lists) { _langs = langs; _lists = lists; }

    public static async Task<LayoutFixer> CreateAsync(IEnumerable<string> languages)
    {
        var langs = new HashSet<string>(languages.Select(l => l.ToLowerInvariant()).Where(l => l is "en" or "ru" or "uk"));
        var lists = new Dictionary<string, WordList>();
        foreach (var l in langs) lists[l] = await WordList.Get(l).ConfigureAwait(false);
        return new LayoutFixer(langs, lists);
    }

    // ------------------------------------------------------------ helpers
    private static Dictionary<char, char> Zip(string a, string b)
    {
        var d = new Dictionary<char, char>();
        for (int i = 0; i < a.Length; i++) d[a[i]] = b[i];
        return d;
    }

    private static Dictionary<char, char> WithExtra(Dictionary<char, char> d)
    {
        d['\\'] = 'ґ';
        d['|'] = 'Ґ';
        return d;
    }

    private static Dictionary<char, char> ReverseLetters(params Dictionary<char, char>[] maps)
    {
        var r = new Dictionary<char, char>();
        foreach (var m in maps)
            foreach (var (k, v) in m)
                if (char.IsLetter(v)) r[v] = k;
        return r;
    }

    private static string Convert(string text, Dictionary<char, char> table)
    {
        var sb = new StringBuilder(text.Length);
        foreach (var ch in text) sb.Append(table.TryGetValue(ch, out var c) ? c : ch);
        return sb.ToString();
    }

    private static string Core(string word)
    {
        var m = CoreRe.Match(word);
        return (m.Success ? m.Groups[1].Value : word).Trim('\'');
    }

    private static int Letters(string word) => Core(word).Count(char.IsLetter);

    private readonly Dictionary<(string, string), double> _scoreCache = new();

    internal double Score(string word, string lang)
    {
        if (!_lists.TryGetValue(lang, out var list)) return 0;
        var core = Core(word).Replace('’', '\'').ToLowerInvariant();
        if (core.Length == 0) return 0;
        if (lang == "en" && Cyr.IsMatch(core)) return 0;
        if (lang != "en" && Latin.IsMatch(core)) return 0;
        if (_scoreCache.TryGetValue((core, lang), out var cached)) return cached;

        double z = list.Zipf(core);
        if (z == 0 && core.Contains('-'))
        {
            // "кто-то": combine the parts like wordfreq does (1/f = sum of 1/f_i).
            var parts = core.Split('-', StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length > 1)
            {
                double inv = 0;
                foreach (var p in parts)
                {
                    double pz = list.Zipf(p);
                    if (pz == 0) { inv = double.PositiveInfinity; break; }
                    inv += Math.Pow(10, -pz);
                }
                z = double.IsInfinity(inv) ? 0 : Math.Max(0, -Math.Log10(inv));
            }
        }
        _scoreCache[(core, lang)] = z;
        return z;
    }

    private IEnumerable<(string text, string lang)> Candidates(string chunk)
    {
        bool hasLat = Latin.IsMatch(chunk), hasCyr = Cyr.IsMatch(chunk);
        if (hasLat && !hasCyr)
        {
            var variants = new List<string> { chunk };
            var m = TrailPunct.Match(chunk);
            if (m.Success) variants.Add(chunk[..m.Index]); // also try trailing punctuation as real punctuation
            foreach (var v in variants)
            {
                var tail = chunk[v.Length..];
                if (_langs.Contains("ru")) yield return (Convert(v, EnToRu) + tail, "ru");
                if (_langs.Contains("uk")) yield return (Convert(v, EnToUa) + tail, "uk");
            }
        }
        else if (hasCyr && !hasLat && _langs.Contains("en"))
        {
            yield return (Convert(chunk, CyrToEn), "en");
        }
    }

    private double OrigScore(string chunk)
    {
        if (Latin.IsMatch(chunk)) return _langs.Contains("en") ? Score(chunk, "en") : 0;
        double best = 0;
        foreach (var l in new[] { "ru", "uk" })
            if (_langs.Contains(l)) best = Math.Max(best, Score(chunk, l));
        return best;
    }

    // ------------------------------------------------------------ live (while typing)
    /// <summary>Is this a known word in that language (common enough not to be a typo)?</summary>
    public bool IsWord(string word, string lang) => Score(word, lang) >= MinScore;

    /// <summary>
    /// One word just finished with a space. <paramref name="typed"/> is what appeared on screen in layout
    /// <paramref name="lang"/>; <paramref name="candidates"/> is what the same keys type in the other layouts.
    /// Stricter than <see cref="Fix"/>: a wrong switch while typing is worse than a missed one.
    /// </summary>
    public (string text, string lang)? FixLive(string typed, string lang, IEnumerable<(string text, string lang)> candidates, string? prevLang, string? recentCyr = null)
    {
        int letters = Letters(typed);
        if (typed.Any(char.IsDigit)) return null;
        if (letters == 1 && prevLang != null && prevLang != lang && !IsOneLetterWord(typed, lang))
        {
            // One letter ("z" → "я", "ш" → "i"): only inside a sentence already in that language.
            foreach (var (text, l) in candidates)
                if (l == prevLang && _langs.Contains(l) && IsOneLetterWord(text, l)) return (text, l);
            return null;
        }
        double orig = Score(typed, lang);
        var cand = candidates.ToList();
        // A symbol that is a letter in the other layout ("dc`" is "всё"): what was typed isn't really "dc".
        if (cand.Any(c => _langs.Contains(c.lang) && Letters(c.text) > letters && Score(c.text, c.lang) >= 4)) orig = Math.Min(orig, 1.0);
        if (orig >= (letters >= 3 ? 3.0 : 4.5)) return null; // a normal word as typed
        (string text, string lang, double s)? best = null;
        foreach (var (text, l) in cand)
        {
            if (!_langs.Contains(l)) continue;
            // "там" is Russian and Ukrainian: the Cyrillic language used last on this line wins a close call.
            double s = Score(text, l) + (l == prevLang ? MajorityBonus : 0) + (l != prevLang && l == recentCyr ? 0.6 : 0);
            if (best == null || s > best.Value.s) best = (text, l, s);
        }
        if (best == null) return null;
        var (bt, bl, bs) = best.Value;
        if (Math.Max(letters, Letters(bt)) < 2) return null;
        if (bl == prevLang) bs -= MajorityBonus;
        else if (bl == recentCyr) bs -= 0.6;
        letters = Math.Max(letters, Letters(bt)); // "lj,hsq" (5 letters) is "добрый" (6)
        bool ok = letters >= 3
            ? bs >= 2.5 && bs >= orig + 1.5
            : prevLang == bl && bs >= 4.5 && bs >= orig + 2.5; // "yf" → "на" only after another word in that language
        return ok ? (bt, bl) : null;
    }

    private static readonly Dictionary<string, string> OneLetter = new()
    {
        ["en"] = "ai", ["ru"] = "авикосуя", ["uk"] = "авійзуяоі",
    };

    public static bool IsOneLetterWord(string word, string lang)
    {
        var core = Core(word).ToLowerInvariant();
        return core.Length == 1 && OneLetter.TryGetValue(lang, out var set) && set.Contains(core[0]);
    }

    /// <summary>
    /// A word typed just before a word that was switched to <paramref name="toLang"/>, left as typed then
    /// ("z", "ye", "[p" before "делать"). Now that the sentence's language is known, should it follow?
    /// </summary>
    public bool FixBefore(string typed, string lang, string converted, string toLang)
    {
        var core = Core(converted);
        if (core.Length == 0 || core.Any(ch => !char.IsLetter(ch) && ch != '\'' && ch != '-')) return false; // "[p" → "хз" is fine, "1" is not
        if (typed.Any(char.IsDigit)) return false;
        if (core.Length == 1) return IsOneLetterWord(converted, toLang) && !IsOneLetterWord(typed, lang);
        // Symbols that are letters in the other layout ("[p" is "хз"): as typed it isn't a word at all.
        bool symbols = Letters(typed) < Letters(converted);
        double so = symbols ? 0 : Score(typed, lang), sc = Score(converted, toLang);
        if (symbols && core.Length >= 2) return true;
        if (sc >= MinScore && sc > so + 0.5) return true;   // "ye" → "ну", "oj" → "що"
        if (so == 0 && sc > 0) return true;                 // "[p" → "хз": nothing as typed, a (rare) word converted
        return so == 0 && core.Length >= 3;                 // not a word at all: a typo in the wrong layout ("ghtdtn" → "превет")
    }

    // ------------------------------------------------------------ main
    public string Fix(string text)
    {
        var parts = Ws.Split(text);
        var words = Enumerable.Range(0, parts.Length)
            .Where(i => parts[i].Length > 0 && !string.IsNullOrWhiteSpace(parts[i]) && Letters(parts[i]) > 0)
            .ToList();
        if (words.Count == 0) return text;

        // Pass 1: score every candidate.
        var info = new Dictionary<int, (double orig, List<(string c, string l, double s)> cands)>();
        foreach (var i in words)
        {
            var cands = Candidates(parts[i]).Select(x => (x.text, x.lang, Score(x.text, x.lang))).ToList();
            info[i] = (OrigScore(parts[i]), cands);
        }

        // Which language did confident (long-word) conversions go to?
        var votes = new Dictionary<string, double>();
        int convertedLong = 0;
        foreach (var i in words)
        {
            var (orig, cands) = info[i];
            if (Letters(parts[i]) < 3 || cands.Count == 0) continue;
            var best = cands.MaxBy(x => x.s);
            if (best.s >= MinScore && best.s >= orig + MarginLong)
            {
                votes[best.l] = votes.GetValueOrDefault(best.l) + best.s;
                convertedLong++;
            }
        }
        string? majority = votes.Count > 0 ? votes.MaxBy(kv => kv.Value).Key : null;
        int longWords = words.Count(i => Letters(parts[i]) >= 3);
        double convertedShare = longWords > 0 ? (double)convertedLong / longWords : 0;

        // Pass 2: decide.
        var output = (string[])parts.Clone();
        foreach (var i in words)
        {
            var (orig, cands) = info[i];
            if (cands.Count == 0) continue;
            var (c, l, s) = cands.MaxBy(x => x.s + (x.l == majority ? MajorityBonus : 0));
            bool ok;
            if (Letters(parts[i]) >= 3)
            {
                ok = s >= MinScore && s >= orig + MarginLong;
                // Not a word either way (a typo typed in the wrong layout), but most of the
                // line was converted: convert it too, the AI step fixes the typo.
                if (!ok && orig == 0 && majority != null && convertedShare >= 0.5)
                {
                    var maj = cands.FirstOrDefault(x => x.l == majority);
                    if (maj.c != null) { c = maj.c; ok = true; }
                }
            }
            else
            {
                // Short words like "z" (я), "b" (и) are ambiguous on their own: change them
                // only if the rest of the line went that way (or there is no rest).
                bool contextOk = majority == l || longWords == 0;
                ok = contextOk && s >= MinScore && s >= orig + MarginShort;
            }
            if (ok) output[i] = c;
        }
        return string.Concat(output);
    }
}
