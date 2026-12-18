using System;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using Retypo.Updates;

namespace Retypo;

/// <summary>
/// Checks GitHub for a newer signed release, downloads it and installs it.
/// Every file is checked against the signed manifest (size + SHA-256) before it's used,
/// and only versions newer than the running one are accepted.
/// </summary>
internal sealed class Updater
{
    public enum Phase { Idle, Checking, UpToDate, Available, Downloading, Ready, Failed }

    private static readonly HttpClient Http = MakeClient();
    private readonly SynchronizationContext? _ui = SynchronizationContext.Current;
    private byte[]? _manifestBytes, _signatureBytes;

    public Phase State { get; private set; } = Phase.Idle;
    public ReleaseManifest? Latest { get; private set; }
    public string? Error { get; private set; }
    public DateTime? LastCheck { get; private set; }
    public int Percent { get; private set; }
    /// <summary>Raised on the UI thread whenever State, Percent or Error change.</summary>
    public event Action? Changed;

    public static Version Current => ReleaseManifest.Norm(typeof(Updater).Assembly.GetName().Version);
    public static string CacheDir => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Retypo", "updates");
    private string VersionDir => Path.Combine(CacheDir, Latest!.Version.ToString(3));

    /// <summary>True when the app's folder is writable (per-user or portable install): no admin prompt needed.</summary>
    public static bool CanInstallSilently => IsWritable(AppConfig.ExeDir);

    private static HttpClient MakeClient()
    {
        var c = new HttpClient(new HttpClientHandler { AllowAutoRedirect = true }) { Timeout = TimeSpan.FromSeconds(60) };
        c.DefaultRequestHeaders.UserAgent.ParseAdd("Retypo-Updater/" + Current.ToString(3));
        return c;
    }

    private void Set(Phase p, string? error = null)
    {
        State = p;
        Error = error;
        if (_ui != null) _ui.Post(_ => Changed?.Invoke(), null);
        else Changed?.Invoke();
    }

    public async Task CheckAsync()
    {
        if (State is Phase.Checking or Phase.Downloading) return;
        if (State == Phase.Ready && Latest != null) return; // already downloaded, waiting to be installed
        Set(Phase.Checking);
        try
        {
            var manifest = await GetBytesAsync(ReleaseManifest.LatestUrl(ReleaseManifest.ManifestName), ReleaseManifest.MaxManifestBytes);
            var sig = await GetBytesAsync(ReleaseManifest.LatestUrl(ReleaseManifest.SignatureName), 1024);
            var m = ReleaseManifest.Verify(manifest, sig);
            LastCheck = DateTime.Now;
            if (m.Version > Current)
            {
                (Latest, _manifestBytes, _signatureBytes) = (m, manifest, sig);
                Log.Write($"update available: {m.Version.ToString(3)}");
                Set(Phase.Available);
            }
            else Set(Phase.UpToDate);
        }
        catch (HttpRequestException e) when (e.StatusCode == System.Net.HttpStatusCode.NotFound)
        {
            LastCheck = DateTime.Now;
            Set(Phase.UpToDate); // no releases published yet
        }
        catch (Exception e)
        {
            Log.Write("update check failed: " + e.Message);
            Set(Phase.Failed, Friendly(e));
        }
    }

    public async Task DownloadAsync()
    {
        if (State != Phase.Available || Latest == null) return;
        Percent = 0;
        Set(Phase.Downloading);
        try
        {
            var dir = VersionDir;
            Directory.CreateDirectory(dir);
            await File.WriteAllBytesAsync(Path.Combine(dir, ReleaseManifest.ManifestName), _manifestBytes!);
            await File.WriteAllBytesAsync(Path.Combine(dir, ReleaseManifest.SignatureName), _signatureBytes!);

            long total = 0, done = 0;
            foreach (var f in Latest.Files) total += f.Size;
            foreach (var f in Latest.Files)
            {
                var target = Path.Combine(dir, f.Name);
                if (File.Exists(target) && Matches(f, target)) { done += f.Size; continue; } // downloaded before
                var part = target + ".part";
                using (var resp = await Http.GetAsync(Latest.AssetUrl(f.Name), HttpCompletionOption.ResponseHeadersRead))
                {
                    resp.EnsureSuccessStatusCode();
                    if (resp.Content.Headers.ContentLength is long len && len != f.Size)
                        throw new InvalidDataException(f.Name + L.T(": неверный размер на сервере"));
                    await using var src = await resp.Content.ReadAsStreamAsync();
                    await using var dst = File.Create(part);
                    var buf = new byte[81920];
                    long got = 0;
                    int n;
                    while ((n = await src.ReadAsync(buf)) > 0)
                    {
                        got += n;
                        if (got > f.Size) throw new InvalidDataException(f.Name + L.T(": файл больше ожидаемого"));
                        await dst.WriteAsync(buf.AsMemory(0, n));
                        int pct = (int)((done + got) * 100 / Math.Max(1, total));
                        if (pct != Percent) { Percent = pct; Set(Phase.Downloading); }
                    }
                }
                ReleaseManifest.CheckFile(f, part);
                File.Move(part, target, true);
                done += f.Size;
            }
            Log.Write($"update {Latest.Version.ToString(3)} downloaded and verified");
            Set(Phase.Ready);
        }
        catch (Exception e)
        {
            Log.Write("update download failed: " + e.Message);
            Set(Phase.Failed, Friendly(e));
        }
    }

    /// <summary>
    /// Installs the downloaded update. Returns true if Retypo must now exit (the new copy is starting).
    /// A writable folder is updated in place; Program Files goes through RetypoSetup.exe with an admin prompt.
    /// </summary>
    public bool Install()
    {
        if (State != Phase.Ready || Latest == null) return false;
        try
        {
            var dir = VersionDir;
            // Re-check the signature and every file right before using them.
            var m = ReleaseManifest.Verify(File.ReadAllBytes(Path.Combine(dir, ReleaseManifest.ManifestName)),
                                           File.ReadAllBytes(Path.Combine(dir, ReleaseManifest.SignatureName)));
            if (m.Version <= Current) throw new InvalidDataException(L.T("это не более новая версия"));

            if (CanInstallSilently)
            {
                ReplaceInPlace(m, dir);
                if (Environment.GetEnvironmentVariable("RETYPO_NO_LAUNCH") != "1")
                    Process.Start(new ProcessStartInfo(Path.Combine(AppConfig.ExeDir, ReleaseManifest.AppExe), "--wait")
                        { UseShellExecute = false, WorkingDirectory = AppConfig.ExeDir });
                Log.Write($"updated in place to {m.Version.ToString(3)}, restarting");
                return true;
            }

            var setup = Path.Combine(AppConfig.ExeDir, ReleaseManifest.SetupExe);
            if (!File.Exists(setup)) throw new FileNotFoundException(L.T("нет RetypoSetup.exe рядом с программой — скачайте установщик заново"));
            Process.Start(new ProcessStartInfo(setup, $"--apply-update \"{dir}\" --pid {Environment.ProcessId}")
                { UseShellExecute = true, Verb = "runas" });
            Log.Write($"started the installer to update to {m.Version.ToString(3)}");
            return true;
        }
        catch (Win32Exception e) when (e.NativeErrorCode == 1223) // the user said "No" to the admin prompt
        {
            Set(Phase.Ready, L.T("Установка отменена"));
            return false;
        }
        catch (Exception e)
        {
            Log.Write("update install failed: " + e.Message);
            Set(Phase.Failed, Friendly(e));
            return false;
        }
    }

    private static void ReplaceInPlace(ReleaseManifest m, string dir)
    {
        var done = new System.Collections.Generic.List<(string target, string old)>();
        try
        {
            foreach (var f in m.Files)
            {
                var src = Path.Combine(dir, f.Name);
                var target = Path.Combine(AppConfig.ExeDir, f.Name);
                if (!File.Exists(src)) continue;
                if (File.Exists(target) && Matches(f, target)) continue;
                ReleaseManifest.CheckFile(f, src);
                var old = target + ".old";
                if (File.Exists(old)) File.Delete(old);
                if (File.Exists(target)) File.Move(target, old); // a running exe can be renamed, not overwritten
                done.Add((target, old));
                File.Copy(src, target);
                ReleaseManifest.CheckFile(f, target);
            }
        }
        catch
        {
            foreach (var (target, old) in done)
                try { if (File.Exists(old)) File.Move(old, target, true); } catch { /* best effort */ }
            throw;
        }
    }

    /// <summary>Removes leftovers of a previous update (old exe copies, downloaded files).</summary>
    public static void CleanUp()
    {
        try
        {
            foreach (var old in Directory.GetFiles(AppConfig.ExeDir, "*.old"))
                try { File.Delete(old); } catch { /* still in use */ }
        }
        catch { /* read-only folder */ }
        try
        {
            if (!Directory.Exists(CacheDir)) return;
            foreach (var d in Directory.GetDirectories(CacheDir))
                if (Version.TryParse(Path.GetFileName(d), out var v) && ReleaseManifest.Norm(v) <= Current)
                    try { Directory.Delete(d, true); } catch { /* in use */ }
        }
        catch { /* ignore */ }
    }

    private static bool Matches(ReleaseFile f, string path)
    {
        try { ReleaseManifest.CheckFile(f, path); return true; }
        catch { return false; }
    }

    private static async Task<byte[]> GetBytesAsync(string url, int max)
    {
        if (!ReleaseManifest.IsAllowedUrl(url)) throw new InvalidDataException(L.T("разрешены только HTTPS-ссылки"));
        using var resp = await Http.GetAsync(url, HttpCompletionOption.ResponseHeadersRead);
        if (!resp.IsSuccessStatusCode) throw new HttpRequestException($"HTTP {(int)resp.StatusCode}", null, resp.StatusCode);
        if (resp.Content.Headers.ContentLength > max) throw new InvalidDataException(L.T("ответ слишком большой"));
        var bytes = await resp.Content.ReadAsByteArrayAsync();
        if (bytes.Length > max) throw new InvalidDataException(L.T("ответ слишком большой"));
        return bytes;
    }

    private static bool IsWritable(string dir)
    {
        try
        {
            var probe = Path.Combine(dir, ".write-test-" + Guid.NewGuid().ToString("N"));
            File.WriteAllText(probe, "");
            File.Delete(probe);
            return true;
        }
        catch { return false; }
    }

    private static string Friendly(Exception e) => e switch
    {
        HttpRequestException or TaskCanceledException => L.T("нет связи с GitHub"),
        InvalidDataException => e.Message,
        UnauthorizedAccessException => L.T("нет доступа к папке программы"),
        _ => e.Message,
    };
}
