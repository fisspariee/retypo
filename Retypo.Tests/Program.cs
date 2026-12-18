// Test script: runs the examples through the local layout fix, and optionally the AI.
//
//   dotnet run --project Retypo.Tests                         local layout fix only, no network
//   dotnet run --project Retypo.Tests -- --providers          ping each provider (uses ..\config.json)
//   dotnet run --project Retypo.Tests -- --ai                 full pipeline on every example
//   add  --config path\to\config.json  to use another config file
using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using Retypo;

Console.OutputEncoding = Encoding.UTF8;

// (input, expected after local layout fix or null, roughly expected after AI or null)
(string src, string? local, string? ai)[] examples =
{
    ("ghbdtn rfr ltkf", "привет как дела", "Привет, как дела?"),
    ("ну я хз че делать завтра пойдем гулять", "ну я хз че делать завтра пойдем гулять",
        "Ну я хз, че делать. Завтра пойдем гулять?"),
    ("руддщ bro", "hello bro", "hello bro"),
    ("ghbdsn ,hfnt", "привіт брате", "Привіт, брате"),
    ("короче я вчера смотрел new episode и там такой plot twist",
        "короче я вчера смотрел new episode и там такой plot twist",
        "Короче, я вчера смотрел new episode, и там такой plot twist."),
    ("Z pfdnhf gjqle d rbyj c lhepmzvb", "Я завтра пойду в кино с друзьями", null),
    ("ш ырщгдв пщ ещ еру ыещку", "i should go to the store", "I should go to the store."),
    ("vjq rjvgm.nth ckjvfkcz", "мой компьютер сломался", null),
    ("я сегодня нге успел поесть потомучто работал", null, "Я сегодня не успел поесть, потому что работал."),
    ("ldfq pfdnhf ctujlyz yt vjue", null, "Давай завтра, сегодня не могу."),
    ("це п'ять хвилин, xtrfq", "це п'ять хвилин, чекай", null),
    ("plan b is ok, see you at 5", "plan b is ok, see you at 5", null),
    ("I love Kubernetes and pgvector", "I love Kubernetes and pgvector", null),
    ("кто-то", "кто-то", null),
};

var sw = Stopwatch.StartNew();
var fixer = await LayoutFixer.CreateAsync(new[] { "ru", "uk", "en" });
Console.WriteLine($"word lists loaded in {sw.ElapsedMilliseconds} ms, memory {GC.GetTotalMemory(true) / 1048576} MB\n");

Console.WriteLine("=== Local layout fix ===");
int ok = 0, bad = 0;
foreach (var (src, local, _) in examples)
{
    var got = fixer.Fix(src);
    string mark = local == null ? "  " : got == local ? "OK" : "XX";
    if (mark == "OK") ok++;
    if (mark == "XX") bad++;
    Console.WriteLine($"[{mark}] {src}\n      -> {got}" + (mark == "XX" ? $"   (expected: {local})" : ""));
}
Console.WriteLine($"\nlocal: {ok} passed, {bad} failed");

string configPath = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "config.json"));
int ci = Array.IndexOf(args, "--config");
if (ci >= 0 && ci + 1 < args.Length) configPath = args[ci + 1];

// Casing post-processing (offline).
Console.WriteLine("\n=== Casing ===");
foreach (var (res, orig, mode, exp) in new[]
{
    ("Привет, как дела? Я вчера был в Kubernetes.", "привет как дела я вчера был в Kubernetes", Casing.Keep, "привет, как дела? я вчера был в Kubernetes."),
    ("Hello bro, NASA said hi.", "hello bro NASA said hi", Casing.Keep, "hello bro, NASA said hi."),
    ("Привет, как дела?", "привет как дела", Casing.Lower, "привет, как дела?"),
    ("Привет, как дела?", "привет как дела", Casing.Auto, "Привет, как дела?"),
})
{
    var got = Casing.Apply(res, orig, mode);
    var ok2 = got == exp;
    if (!ok2) bad++;
    Console.WriteLine($"[{(ok2 ? "OK" : "XX")}] {mode}: {got}" + (ok2 ? "" : $"   (expected: {exp})"));
}

if (args.Length >= 1 && args[0] == "--release-keygen") return ReleaseTool.KeyGen();
if (args.Length >= 1 && args[0] == "--release-tests") return ReleaseTool.Tests();
if (args.Length >= 1 && args[0] == "--update-test") return UpdateTest.Run();
if (args.Length >= 3 && args[0] == "--release-sign") return ReleaseTool.Sign(args[1], args[2]);

int ci2 = Array.IndexOf(args, "--icon-concepts");
if (ci2 >= 0 && ci2 + 1 < args.Length) { IconConcepts.Render(args[ci2 + 1]); return 0; }

int ii = Array.IndexOf(args, "--icon");
if (ii >= 0 && ii + 1 < args.Length)
{
    // --icon <dir>: writes app.ico and PNG previews of the logo.
    var dir = args[ii + 1];
    System.IO.Directory.CreateDirectory(dir);
    Retypo.AppIcon.SaveIco(System.IO.Path.Combine(dir, "app.ico"));
    foreach (var size in new[] { 16, 24, 32, 48, 256 })
        foreach (var on in new[] { true, false })
            using (var bmp = Retypo.AppIcon.Render(size, on))
                bmp.Save(System.IO.Path.Combine(dir, $"icon_{size}{(on ? "" : "_off")}.png"));
    Console.WriteLine("icon written to " + dir);
    return 0;
}

if (args.Contains("--live-tests")) return LiveTests.Run() == 0 ? 0 : 1;
if (args.Contains("--scroll-test")) return Screens.ScrollTest() == 0 ? 0 : 1;

int li = Array.IndexOf(args, "--lang");
Retypo.L.Set(li >= 0 && li + 1 < args.Length ? args[li + 1] : "ru");

int si = Array.IndexOf(args, "--screens");
if (si >= 0 && si + 1 < args.Length) Screens.Render(args[si + 1], configPath);

if (args.Contains("--providers") || args.Contains("--ai") || args.Contains("--casing"))
{
    if (!File.Exists(configPath)) { Console.WriteLine($"\nNo config at {configPath}"); return bad == 0 ? 0 : 1; }
    var cfg = AppConfig.Load(configPath);
    Console.WriteLine($"\nconfig: {configPath}");

    if (args.Contains("--providers"))
    {
        Console.WriteLine("\n=== Providers one by one ===");
        foreach (var p in cfg.Providers)
        {
            if (!p.HasKey) { Console.WriteLine($"- {p.Name}: no key"); continue; }
            var one = AppConfig.Load(configPath);
            one.Providers = new() { p };
            p.Enabled = true;
            one.TimeoutSec = one.TotalTimeoutSec = 30;
            var t = Stopwatch.StartNew();
            try
            {
                var (o, _) = await AiClient.CorrectAsync(fixer.Fix("ghbdtn rfr ltkf? z dxthf yt cvju ghbqnb"), one);
                Console.WriteLine($"- {p.Name} ({p.Model}): OK {t.Elapsed.TotalSeconds:0.0}s -> {o}");
            }
            catch (Exception e)
            {
                Console.WriteLine($"- {p.Name} ({p.Model}): FAIL {e.Message}");
            }
        }
    }

    if (args.Contains("--casing"))
    {
        Console.WriteLine("\n=== AI with each casing mode ===");
        foreach (var mode in new[] { Casing.Auto, Casing.Keep, Casing.Lower })
        {
            cfg.Capitalization = mode;
            foreach (var src in new[] { "ghbdtn rfr ltkf z dxthf ckjvfk yjenbr", "ну я хз че делать завтра пойдем гулять с Олегом" })
            {
                var lf = fixer.Fix(src);
                try
                {
                    var (o, _) = await AiClient.CorrectAsync(lf, cfg);
                    Console.WriteLine($"{mode,-5} {Casing.Apply(o, lf, mode)}");
                }
                catch (Exception e) { Console.WriteLine($"{mode,-5} FAIL {e.Message}"); }
            }
        }
        cfg.Capitalization = Casing.Auto;
    }

    if (args.Contains("--ai"))
    {
        Console.WriteLine("\n=== Full pipeline (local + AI) ===");
        foreach (var (src, _, ai) in examples)
        {
            var t = Stopwatch.StartNew();
            string outText, prov;
            try { (outText, prov) = await AiClient.CorrectAsync(fixer.Fix(src), cfg); }
            catch (Exception e) { (outText, prov) = ($"<FAILED: {e.Message}>", "-"); }
            Console.WriteLine($"{src}\n   -> {outText}  [{prov}, {t.Elapsed.TotalSeconds:0.0}s]"
                              + (ai != null ? $"\n      (roughly expected: {ai})" : ""));
        }
    }
}
return bad == 0 ? 0 : 1;
