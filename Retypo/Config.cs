using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Retypo;

public sealed class ProviderConfig
{
    public string Name { get; set; } = "";
    public bool Enabled { get; set; } = true;
    public string BaseUrl { get; set; } = "";
    public string Model { get; set; } = "";
    public string ApiKey { get; set; } = "";
    /// <summary>Optional: name of an environment variable that holds the key.</summary>
    public string? ApiKeyEnv { get; set; }
    /// <summary>Extra JSON fields merged into the request, e.g. {"reasoning_effort": "low"}.</summary>
    public JsonObject? ExtraBody { get; set; }

    public string ResolveKey()
    {
        if (!string.IsNullOrEmpty(ApiKeyEnv))
        {
            var v = Environment.GetEnvironmentVariable(ApiKeyEnv);
            if (!string.IsNullOrEmpty(v)) return v;
        }
        return ApiKey ?? "";
    }

    public bool HasKey
    {
        get
        {
            var k = ResolveKey();
            return k.Length > 0 && !k.StartsWith("PASTE_", StringComparison.Ordinal);
        }
    }
}

public sealed class AppConfig
{
    public string HotkeyFix { get; set; } = "ctrl+alt+f";
    public string HotkeyUndo { get; set; } = "ctrl+alt+z";
    public List<string> Languages { get; set; } = new() { "ru", "uk", "en" };
    public bool UseAi { get; set; } = true;
    public bool LocalLayoutFix { get; set; } = true;
    /// <summary>"auto" = capital letters by the rules, "keep" = as typed, "lower" = all lowercase.</summary>
    public string Capitalization { get; set; } = Casing.Auto;
    public double TimeoutSec { get; set; } = 5;
    public double TotalTimeoutSec { get; set; } = 12;
    /// <summary>Off by default: the tray icon already shows "working" and "fixed"; a pop-up for every fix is noise.</summary>
    public bool NotifySuccess { get; set; } = false;
    public bool RestoreClipboard { get; set; } = true;
    public int RestoreDelayMs { get; set; } = 400;
    public bool SelectLineIfNothingSelected { get; set; } = true;
    /// <summary>Hotkey with nothing selected: "all" = the whole text in the field (Ctrl+A), "line" = the line up to the cursor, "none".</summary>
    public string WhenNothingSelected { get; set; } = NothingSelected.All;
    /// <summary>Switch the layout of a wrongly typed word right after the space, like Punto Switcher.</summary>
    public bool LiveLayoutFix { get; set; } = true;
    /// <summary>Words the user put back with the undo hotkey after an automatic switch: never switched again.</summary>
    public List<string> LiveIgnoreWords { get; set; } = new();
    /// <summary>Interface language: "ru", "uk", "en", or "" = like Windows.</summary>
    public string UiLanguage { get; set; } = "";
    /// <summary>"auto" = download and install by itself, "ask" = notify and wait, "off" = never check.</summary>
    public string UpdateMode { get; set; } = UpdateModes.Ask;
    /// <summary>Version that last ran, to say "updated to X" once.</summary>
    public string LastVersion { get; set; } = "";
    /// <summary>Programs where only the typing-time layout fix is off (the hotkey still works).</summary>
    public List<string> LiveExcludedApps { get; set; } = new();
    /// <summary>One-time clean-ups already applied to this file.</summary>
    public int Migrations { get; set; }

    public List<string> ExcludedApps { get; set; } = new()
    {
        "cmd.exe", "powershell.exe", "pwsh.exe", "windowsterminal.exe", "wt.exe", "conhost.exe",
        "mintty.exe", "putty.exe", "keepass.exe", "keepassxc.exe", "1password.exe", "bitwarden.exe",
        "csgo.exe", "cs2.exe", "dota2.exe", "valorant.exe", "valorant-win64-shipping.exe",
        "leagueclient.exe", "league of legends.exe", "fortniteclient-win64-shipping.exe",
        "gta5.exe", "robloxplayerbeta.exe", // Minecraft Java: the typing fix follows its chat (T or / opens it)
    };

    public List<ProviderConfig> Providers { get; set; } = DefaultProviders();

    public static List<ProviderConfig> DefaultProviders() => new()
    {
        new() { Name = "Gemini Flash-Lite", BaseUrl = "https://generativelanguage.googleapis.com/v1beta/openai/",
                Model = "gemini-3.1-flash-lite", ApiKey = "PASTE_GEMINI_KEY_HERE", ExtraBody = new JsonObject() },
        new() { Name = "Groq gpt-oss-120b", BaseUrl = "https://api.groq.com/openai/v1",
                Model = "openai/gpt-oss-120b", ApiKey = "PASTE_GROQ_KEY_HERE",
                ExtraBody = new JsonObject { ["reasoning_effort"] = "low" } },
        new() { Name = "Gemini Gemma 4 (запасная)", Enabled = false,
                BaseUrl = "https://generativelanguage.googleapis.com/v1beta/openai/",
                Model = "gemma-4-31b-it", ApiKey = "PASTE_GEMINI_KEY_HERE", ExtraBody = new JsonObject() },
    };

    // ------------------------------------------------------------ file
    public static readonly JsonSerializerOptions Json = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower,
        WriteIndented = true,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };

    public static string ExeDir { get; } = Environment.GetEnvironmentVariable("RETYPO_EXE_DIR") is { Length: > 0 } d ? d : AppContext.BaseDirectory; // override only for tests

    /// <summary>
    /// Where config.json, stats.json and the log live. A portable copy (config.json already next to the exe)
    /// keeps them there; an installed copy uses %APPDATA%\Retypo, because Program Files is read-only for apps
    /// and the API keys should stay in the user's own profile.
    /// </summary>
    public static string AppDir { get; } = PickDataDir();
    public static string ConfigPath => Path.Combine(AppDir, "config.json");
    public static string UserDataDir =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Retypo");

    private static string PickDataDir()
    {
        var env = Environment.GetEnvironmentVariable("RETYPO_DATA");
        string dir = !string.IsNullOrEmpty(env) ? env
            : File.Exists(Path.Combine(ExeDir, "config.json")) || File.Exists(Path.Combine(ExeDir, "portable")) ? ExeDir
            : UserDataDir;
        try { Directory.CreateDirectory(dir); } catch { /* reported when saving */ }
        return dir;
    }

    /// <summary>Loads config.json next to the exe, creating it with defaults on first run.</summary>
    /// <summary>config.json didn't exist yet: this is the first run.</summary>
    public static bool CreatedNew { get; private set; }

    public static AppConfig Load(string? path = null)
    {
        path ??= ConfigPath;
        if (!File.Exists(path))
        {
            CreatedNew = true;
            var def = new AppConfig();
            def.Save(path);
            return def;
        }
        var cfg = JsonSerializer.Deserialize<AppConfig>(File.ReadAllText(path), Json) ?? new AppConfig();
        cfg.Providers ??= new();
        cfg.Languages ??= new() { "ru", "uk", "en" };
        cfg.ExcludedApps ??= new();
        cfg.LiveIgnoreWords ??= new();
        cfg.LiveExcludedApps ??= new();
        if (cfg.Migrations < 1)
        {
            // 2.5.6: the free OpenRouter models mostly answer "rate limit" or slowly, which delays the fallback. Off, key kept.
            foreach (var p in cfg.Providers)
                if (p.Model is "openrouter/free" or "google/gemma-4-31b-it:free") p.Enabled = false;
            cfg.Migrations = 1;
            try { cfg.Save(path); } catch (Exception e) { Log.Write("migration save: " + e.Message); }
        }
        cfg.WhenNothingSelected = NothingSelected.Normalize(cfg.WhenNothingSelected);
        if (!cfg.SelectLineIfNothingSelected && cfg.WhenNothingSelected == NothingSelected.All) cfg.WhenNothingSelected = NothingSelected.None; // old switch was off
        foreach (var p in cfg.Providers) // English names of the old presets
            p.Name = p.Name switch
            {
                "OpenRouter auto free router" => "OpenRouter: любая бесплатная",
                "Gemini Gemma 4 (try it)" => "Gemini Gemma 4 (запасная)",
                _ => p.Name,
            };
        return cfg;
    }

    public void Save(string? path = null) => AtomicFile.WriteAllText(path ?? ConfigPath, JsonSerializer.Serialize(this, Json));

    /// <summary>config.json can't be read: keep a copy so the keys in it aren't lost when defaults are saved.</summary>
    public static string? BackUpBroken()
    {
        try
        {
            if (!File.Exists(ConfigPath)) return null;
            var copy = Path.Combine(AppDir, $"config.broken-{DateTime.Now:yyyyMMdd-HHmmss}.json");
            File.Copy(ConfigPath, copy, true);
            return copy;
        }
        catch (Exception e) { Log.Write("backup of broken config failed: " + e.Message); return null; }
    }
}

public static class UpdateModes
{
    public const string Auto = "auto", Ask = "ask", Off = "off";
    public static string Normalize(string? m) => m?.ToLowerInvariant() switch { Auto => Auto, Off => Off, _ => Ask };
}

/// <summary>Writes to a temp file first, so a crash or full disk never leaves a half-written file.</summary>
internal static class AtomicFile
{
    public static void WriteAllText(string path, string text)
    {
        var tmp = path + ".tmp";
        File.WriteAllText(tmp, text);
        if (File.Exists(path)) File.Replace(tmp, path, null);
        else File.Move(tmp, path);
    }
}

internal static class NothingSelected
{
    public const string All = "all", Line = "line", None = "none";
    public static string Normalize(string? v) => v is Line or None ? v : All;
}
