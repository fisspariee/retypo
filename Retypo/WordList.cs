using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Text;
using System.Threading.Tasks;

namespace Retypo;

/// <summary>
/// Word-frequency list for one language (exported from the `wordfreq` project by
/// tools/export_wordlists.py). All words live in one string and are binary-searched,
/// which keeps memory low (~15 MB for all three languages).
/// </summary>
internal sealed class WordList
{
    private readonly string _all;
    private readonly int[] _starts; // _starts[i]..._starts[i+1] is word i
    private readonly byte[] _zipf;  // zipf * 10

    private WordList(string all, int[] starts, byte[] zipf) { _all = all; _starts = starts; _zipf = zipf; }

    public int Count => _zipf.Length;

    public static WordList Load(Stream gz)
    {
        using var reader = new StreamReader(new GZipStream(gz, CompressionMode.Decompress), Encoding.UTF8);
        var sb = new StringBuilder(4 << 20);
        var starts = new List<int>(500_000);
        var zipf = new List<byte>(500_000);
        string? line;
        while ((line = reader.ReadLine()) != null)
        {
            int tab = line.IndexOf('\t');
            if (tab <= 0) continue;
            starts.Add(sb.Length);
            sb.Append(line, 0, tab);
            zipf.Add(byte.Parse(line.AsSpan(tab + 1)));
        }
        starts.Add(sb.Length);
        return new WordList(sb.ToString(), starts.ToArray(), zipf.ToArray());
    }

    /// <summary>Zipf frequency (0..8) of an exact lower-case word, 0 if unknown.</summary>
    public double Zipf(ReadOnlySpan<char> word)
    {
        int lo = 0, hi = _zipf.Length - 1;
        while (lo <= hi)
        {
            int mid = (lo + hi) >>> 1;
            var w = _all.AsSpan(_starts[mid], _starts[mid + 1] - _starts[mid]);
            int c = w.SequenceCompareTo(word);
            if (c == 0) return _zipf[mid] / 10.0;
            if (c < 0) lo = mid + 1; else hi = mid - 1;
        }
        return 0;
    }

    // ------------------------------------------------------------ loading
    private static readonly Dictionary<string, Task<WordList>> Cache = new();

    /// <summary>Starts loading the embedded list for a language ("en", "ru", "uk") in the background.</summary>
    public static Task<WordList> Get(string lang)
    {
        lock (Cache)
        {
            if (!Cache.TryGetValue(lang, out var t))
            {
                t = Task.Run(() =>
                {
                    var asm = typeof(WordList).Assembly;
                    using var s = asm.GetManifestResourceStream($"{lang}.tsv.gz")
                                  ?? throw new InvalidOperationException($"word list '{lang}' is not embedded");
                    return Load(s);
                });
                Cache[lang] = t;
            }
            return t;
        }
    }
}
