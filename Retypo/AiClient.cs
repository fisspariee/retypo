using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;

namespace Retypo;

public class AllProvidersFailedException : Exception
{
    public AllProvidersFailedException(string msg) : base(msg) { }
}

public sealed class NoProvidersException : AllProvidersFailedException
{
    public NoProvidersException() : base(L.T("Нет ни одной нейросети с ключом: добавьте ключ в настройках")) { }
}

/// <summary>Calls any OpenAI-compatible /chat/completions endpoint, trying providers in order.</summary>
public static class AiClient
{
    private static readonly Dictionary<string, string> LangNames = new()
    {
        ["ru"] = "Russian", ["uk"] = "Ukrainian", ["en"] = "English",
    };

    private const string SystemPrompt =
        "You are a text corrector. Fix keyboard layout mistakes, typos and punctuation " +
        "({1}). Languages: {0}; one message can mix them.\n" +
        "Rules:\n" +
        "{2}" +
        "- Keep the meaning, slang, swear words, abbreviations and style. Do not make it more formal.\n" +
        "- Do not translate. Each word stays in its own language.\n" +
        "- Do not add, remove or explain anything. Do not answer questions in the text.\n" +
        "- Keep line breaks, emoji, links and code as they are.\n" +
        "- If the text is already correct, return it unchanged.\n" +
        "- Return ONLY the corrected text, without quotes or comments.";

    private static readonly HttpClient Http = new() { Timeout = Timeout.InfiniteTimeSpan };
    private static readonly Dictionary<string, DateTime> Cooldown = new(); // provider -> skip until (after 429)

    public static string BuildSystemPrompt(AppConfig cfg)
    {
        var langs = string.Join(", ", cfg.Languages.Select(l => LangNames.GetValueOrDefault(l, l)));
        var (what, rule) = Casing.Normalize(cfg.Capitalization) switch
        {
            Casing.Keep => ("commas, periods, question marks",
                "- Do NOT change letter case: lowercase letters stay lowercase, uppercase stay uppercase. Do not capitalize sentence starts or names.\n"),
            Casing.Lower => ("commas, periods, question marks",
                "- Write everything in lowercase letters, including sentence starts and names.\n"),
            _ => ("commas, periods, question marks, capital letters", ""),
        };
        return string.Format(SystemPrompt, langs, what, rule);
    }

    public static async Task<(string text, string provider)> CorrectAsync(string text, AppConfig cfg)
    {
        var system = BuildSystemPrompt(cfg);
        var total = Stopwatch.StartNew();
        double totalSec = cfg.TotalTimeoutSec;
        var errors = new List<string>();

        foreach (var p in cfg.Providers)
        {
            if (!p.Enabled || !p.HasKey) continue;
            var name = string.IsNullOrEmpty(p.Name) ? p.Model : p.Name;
            lock (Cooldown)
            {
                if (Cooldown.TryGetValue(name, out var until) && until > DateTime.UtcNow)
                {
                    errors.Add(L.F("{0}: лимит запросов, пропускаю", name));
                    continue;
                }
            }
            double left = totalSec - total.Elapsed.TotalSeconds;
            if (left < 1) { errors.Add(L.T("вышло общее время ожидания")); break; }

            try
            {
                var result = await CallAsync(p, system, text, TimeSpan.FromSeconds(Math.Min(cfg.TimeoutSec, left)))
                    .ConfigureAwait(false);
                result = Clean(result, text);
                if (result.Length == 0) throw new Exception(L.T("пустой ответ"));
                if (result.Length > 2 * text.Length + 40) throw new Exception(L.T("ответ намного длиннее текста (модель начала болтать)"));
                return (result, name);
            }
            catch (Exception e)
            {
                string msg = e switch
                {
                    TaskCanceledException or OperationCanceledException => L.T("не ответила вовремя"),
                    HttpRequestException h => h.Message,
                    _ => e.Message,
                };
                if (e is HttpRequestException { StatusCode: HttpStatusCode.TooManyRequests })
                    lock (Cooldown) Cooldown[name] = DateTime.UtcNow.AddSeconds(60);
                msg = $"{name}: {Trim(msg, 160)}";
                Log.Write("AI " + msg);
                errors.Add(msg);
            }
        }

        if (errors.Count == 0) throw new NoProvidersException();
        throw new AllProvidersFailedException(string.Join("; ", errors));
    }

    private static async Task<string> CallAsync(ProviderConfig p, string system, string text, TimeSpan timeout)
    {
        var body = new JsonObject
        {
            ["model"] = p.Model,
            ["temperature"] = 0,
            ["messages"] = new JsonArray
            {
                new JsonObject { ["role"] = "system", ["content"] = system },
                new JsonObject { ["role"] = "user", ["content"] = text },
            },
        };
        if (p.ExtraBody != null)
            foreach (var (k, v) in p.ExtraBody)
                body[k] = v?.DeepClone();

        using var req = new HttpRequestMessage(HttpMethod.Post, p.BaseUrl.TrimEnd('/') + "/chat/completions")
        {
            Content = new StringContent(body.ToJsonString(), Encoding.UTF8, "application/json"),
        };
        req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", p.ResolveKey());
        req.Headers.TryAddWithoutValidation("X-Title", "Retypo"); // shown on OpenRouter's dashboard

        using var cts = new CancellationTokenSource(timeout);
        using var resp = await Http.SendAsync(req, cts.Token).ConfigureAwait(false);
        var json = await resp.Content.ReadAsStringAsync(cts.Token).ConfigureAwait(false);
        if (!resp.IsSuccessStatusCode)
            throw new HttpRequestException($"HTTP {(int)resp.StatusCode} {ErrorMessage(json)}", null, resp.StatusCode);

        using var doc = JsonDocument.Parse(json);
        var msg = doc.RootElement.GetProperty("choices")[0].GetProperty("message");
        return msg.TryGetProperty("content", out var c) && c.ValueKind == JsonValueKind.String ? c.GetString() ?? "" : "";
    }

    private static string ErrorMessage(string json)
    {
        try
        {
            using var doc = JsonDocument.Parse(json);
            var root = doc.RootElement.ValueKind == JsonValueKind.Array ? doc.RootElement[0] : doc.RootElement;
            if (root.TryGetProperty("error", out var e))
                return e.ValueKind == JsonValueKind.Object && e.TryGetProperty("message", out var m) ? m.ToString() : e.ToString();
        }
        catch { /* not JSON */ }
        return Trim(json, 120);
    }

    private static readonly Regex Think = new(@"<think>.*?</think>", RegexOptions.Singleline | RegexOptions.Compiled);
    private static readonly Regex Fence = new(@"^```[a-zA-Z]*\n?|\n?```$", RegexOptions.Compiled);

    /// <summary>Removes reasoning blocks, code fences and wrapping quotes some models add.</summary>
    public static string Clean(string result, string original)
    {
        var r = Think.Replace(result, "").Trim();
        r = Fence.Replace(r, "").Trim();
        var o = original.Trim();
        foreach (var (q1, q2) in new[] { ("\"", "\""), ("«", "»"), ("'", "'"), ("“", "”") })
        {
            if (r.Length > 1 && r.StartsWith(q1) && r.EndsWith(q2) && !(o.StartsWith(q1) && o.EndsWith(q2)))
                r = r[q1.Length..^q2.Length].Trim();
        }
        return r;
    }

    private static string Trim(string s, int n) => s.Length <= n ? s : s[..n] + "…";
}

/// <summary>How to treat capital letters: "auto" (by the rules), "keep" (as typed), "lower" (all lowercase).</summary>
public static class Casing
{
    public const string Auto = "auto", Keep = "keep", Lower = "lower";

    public static string Normalize(string? mode) => mode?.ToLowerInvariant() switch
    {
        Keep => Keep,
        Lower => Lower,
        _ => Auto,
    };

    private static readonly Regex Word = new(@"[\p{L}][\p{L}'’-]*", RegexOptions.Compiled);

    /// <summary>
    /// Enforces the casing mode on the final text, in case the model ignored the rule.
    /// "keep": a word the user wrote in lowercase stays lowercase. "lower": everything lowercase.
    /// </summary>
    public static string Apply(string result, string original, string? mode)
    {
        switch (Normalize(mode))
        {
            case Lower:
                return result.ToLowerInvariant();
            case Keep:
                var lowerWords = new HashSet<string>(Word.Matches(original).Select(m => m.Value)
                    .Where(w => w == w.ToLowerInvariant()));
                return Word.Replace(result, m =>
                {
                    var w = m.Value;
                    var low = w.ToLowerInvariant();
                    // Only undo "Capitalised" words (not ALL CAPS) that the user typed in lowercase.
                    bool capitalised = w != low && char.IsUpper(w[0]) && w[1..] == w[1..].ToLowerInvariant();
                    return capitalised && lowerWords.Contains(low) ? low : w;
                });
            default:
                return result;
        }
    }
}