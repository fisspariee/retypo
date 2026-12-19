using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;

namespace Retypo;

/// <summary>One hotkey use. Never contains the text itself, only its length.</summary>
internal sealed class FixRecord
{
    public DateTime Time { get; set; }
    public string App { get; set; } = "";
    /// <summary>"fixed", "clean" (nothing to fix), "error".</summary>
    public string Result { get; set; } = "fixed";
    public string Provider { get; set; } = "";
    public int Ms { get; set; }
    public int Chars { get; set; }
}

/// <summary>Usage statistics for the dashboard, kept in stats.json next to the exe.</summary>
internal sealed class Stats
{
    private const int KeepRecent = 300;

    public int Total { get; set; }
    /// <summary>Words fixed while typing (the layout switch), part of <see cref="Total"/>.</summary>
    public int LiveWords { get; set; }
    public long TotalChars { get; set; }
    /// <summary>Fixes per day, key "yyyy-MM-dd".</summary>
    public Dictionary<string, int> Daily { get; set; } = new();
    public Dictionary<string, int> ByProvider { get; set; } = new();
    public List<FixRecord> Recent { get; set; } = new();

    public static string StatsPath => Path.Combine(AppConfig.AppDir, "stats.json");

    public static Stats Load(string? path = null)
    {
        try
        {
            path ??= StatsPath;
            if (File.Exists(path))
                return JsonSerializer.Deserialize<Stats>(File.ReadAllText(path), AppConfig.Json) ?? new Stats();
        }
        catch (Exception e) { Log.Write("stats load failed: " + e.Message); }
        return new Stats();
    }

    public void Save(string? path = null)
    {
        try { AtomicFile.WriteAllText(path ?? StatsPath, JsonSerializer.Serialize(this, AppConfig.Json)); }
        catch (Exception e) { Log.Write("stats save failed: " + e.Message); }
    }

    public void Add(FixRecord r)
    {
        Recent.Insert(0, r);
        if (Recent.Count > KeepRecent) Recent.RemoveRange(KeepRecent, Recent.Count - KeepRecent);
        if (r.Result != "fixed") return;
        Total++;
        TotalChars += r.Chars;
        var day = r.Time.ToString("yyyy-MM-dd");
        Daily[day] = Daily.GetValueOrDefault(day) + 1;
        if (r.Provider.Length > 0) ByProvider[r.Provider] = ByProvider.GetValueOrDefault(r.Provider) + 1;
    }

    private DateTime _lastLiveSave;

    /// <summary>A word switched while typing: counted in the totals, but not listed among recent fixes.</summary>
    public void AddLive(int chars, int words = 1)
    {
        Total++;
        LiveWords += words;
        TotalChars += chars;
        var day = DateTime.Now.ToString("yyyy-MM-dd");
        Daily[day] = Daily.GetValueOrDefault(day) + 1;
        ByProvider["local"] = ByProvider.GetValueOrDefault("local") + 1;
        if (DateTime.Now - _lastLiveSave > TimeSpan.FromSeconds(30)) { _lastLiveSave = DateTime.Now; Save(); }
    }

    public int OnDay(DateTime day) => Daily.GetValueOrDefault(day.ToString("yyyy-MM-dd"));

    /// <summary>Average time of successful AI fixes among the recent ones, in seconds.</summary>
    public double AverageSeconds()
    {
        var ok = Recent.Where(r => r.Result == "fixed" && r.Ms > 0).Take(50).ToList();
        return ok.Count == 0 ? 0 : ok.Average(r => r.Ms) / 1000.0;
    }

    /// <summary>Share of hotkey uses that ended without an error, among the recent ones.</summary>
    public double SuccessRate()
    {
        var last = Recent.Take(100).ToList();
        return last.Count == 0 ? 1 : last.Count(r => r.Result != "error") / (double)last.Count;
    }

    /// <summary>Made-up data for screenshots.</summary>
    public static Stats Demo()
    {
        var s = new Stats();
        var rnd = new Random(7);
        s.LiveWords = 1284;
        var now = DateTime.Now;
        string[] apps = { "telegram.exe", "chrome.exe", "discord.exe", "winword.exe", "code.exe" };
        string[] providers = { "Gemini Flash-Lite", "Gemini Flash-Lite", "Gemini Flash-Lite", "Groq gpt-oss-120b", "local" };
        for (int d = 40; d >= 0; d--)
        {
            int n = d == 0 ? 9 : rnd.Next(3, 26);
            for (int i = 0; i < n; i++)
            {
                var t = now.Date.AddDays(-d).AddMinutes((d == 0 ? rnd.Next(0, (int)now.TimeOfDay.TotalMinutes + 1) : rnd.Next(8 * 60, 23 * 60)));
                var p = providers[rnd.Next(providers.Length)];
                var result = rnd.Next(30) == 0 ? "error" : rnd.Next(12) == 0 ? "clean" : "fixed";
                s.Add(new FixRecord
                {
                    Time = t, App = apps[rnd.Next(apps.Length)], Result = result, Provider = result == "error" ? "" : p,
                    Ms = p == "local" ? 40 : rnd.Next(400, 1400), Chars = rnd.Next(12, 240),
                });
            }
        }
        s.Recent = s.Recent.OrderByDescending(r => r.Time).ToList();
        return s;
    }
}
