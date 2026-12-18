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
    public bool NotifySuccess { get; set; } = true;
    public bool RestoreClipboard { get; set; } = true;
    public int RestoreDelayMs { get; set; } = 400;
    public bool SelectLineIfNothingSelected { get; set; } = true;

    public List<string> ExcludedApps { get; set; } = new()
    {
        "cmd.exe", "powershell.exe", "pwsh.exe", "windowsterminal.exe", "wt.exe", "conhost.exe",
        "mintty.exe", "putty.exe", "keepass.exe", "keepassxc.exe", "1password.exe", "bitwarden.exe",
        "csgo.exe", "cs2.exe", "dota2.exe", "valorant.exe", "valorant-win64-shipping.exe",
        "leagueclient.exe", "league of legends.exe", "fortniteclient-win64-shipping.exe",
        "gta5.exe", "minecraft.exe", "javaw.exe", "robloxplayerbeta.exe",
    };

    public List<ProviderConfig> Providers { get; set; } = DefaultProviders();

    public static List<ProviderConfig> DefaultProviders() => new()
    {
        new() { Name = "Gemini Flash-Lite", BaseUrl = "https://generativelanguage.googleapis.com/v1beta/openai/",
                Model = "gemini-3.1-flash-lite", ApiKey = "PASTE_GEMINI_KEY_HERE", ExtraBody = new JsonObject() },
        new() { Name = "Groq gpt-oss-120b", BaseUrl = "https://api.groq.com/openai/v1",
                Model = "openai/gpt-oss-120b", ApiKey = "PASTE_GROQ_KEY_HERE",
                ExtraBody = new JsonObject { ["reasoning_effort"] = "low" } },
        new() { Name = "OpenRouter Gemma 4 31B (free)", BaseUrl = "https://openrouter.ai/api/v1",
                Model = "google/gemma-4-31b-it:free", ApiKey = "PASTE_OPENROUTER_KEY_HERE", ExtraBody = new JsonObject() },
        new() { Name = "OpenRouter auto free router", BaseUrl = "https://openrouter.ai/api/v1",
                Model = "openrouter/free", ApiKey = "PASTE_OPENROUTER_KEY_HERE", ExtraBody = new JsonObject() },
        new() { Name = "Gemini Gemma 4 (try it)", Enabled = false,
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

    public static string AppDir => AppContext.BaseDirectory;
    public static string ConfigPath => Path.Combine(AppDir, "config.json");

    /// <summary>Loads config.json next to the exe, creating it with defaults on first run.</summary>
    public static AppConfig Load(string? path = null)
    {
        path ??= ConfigPath;
        if (!File.Exists(path))
        {
            var def = new AppConfig();
            def.Save(path);
            return def;
        }
        var cfg = JsonSerializer.Deserialize<AppConfig>(File.ReadAllText(path), Json) ?? new AppConfig();
        cfg.Providers ??= new();
        cfg.Languages ??= new() { "ru", "uk", "en" };
        cfg.ExcludedApps ??= new();
        return cfg;
    }

    public void Save(string? path = null) =>
        File.WriteAllText(path ?? ConfigPath, JsonSerializer.Serialize(this, Json));
}
