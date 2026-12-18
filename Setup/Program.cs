using Retypo;
using System;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Windows.Forms;

namespace RetypoSetup;

/// <summary>
/// RetypoSetup.exe
///   (no args)                       install wizard
///   --elevated-install ...          the admin part of a Program Files install (started by the wizard)
///   --uninstall [--quiet]           uninstall (from Apps &amp; features)
///   --apply-update DIR --pid N      install a downloaded, signed update (started by Retypo)
/// </summary>
internal static class Program
{
    [STAThread]
    private static int Main(string[] args)
    {
        Application.EnableVisualStyles();
        Application.SetCompatibleTextRenderingDefault(false);
        Log.Write("start: " + string.Join(" ", args));
        L.Set(Arg(args, "--lang") ?? InstalledLanguage());
        try
        {
            if (Has(args, "--apply-update")) return Update(args);
            if (Has(args, "--uninstall")) return Uninstall(args);
            if (Has(args, "--elevated-install"))
            {
                var form = new SetupForm(SetupForm.Mode.ElevatedInstall, InstallOptions.Parse(args));
                if (int.TryParse(Arg(args, "--x"), out int x) && int.TryParse(Arg(args, "--y"), out int y))
                {
                    form.StartPosition = FormStartPosition.Manual;
                    form.Location = new System.Drawing.Point(x, y);
                }
                Application.Run(form);
                return form.ResultCode;
            }
            if (Has(args, "--screens")) return Screens.Render(Arg(args, "--screens") ?? "screens");
            if (Has(args, "--test-install")) return TestInstall(args);
            if (Has(args, "--test-runtime")) return TestRuntime();
            if (Has(args, "--test-apply-update"))
            {
                var e = new Engine { Step = (i, st, n) => Log.Write($"update step {i} {st} {n}") };
                try { e.ApplyUpdateAsync(Arg(args, "--test-apply-update") ?? "", 0).GetAwaiter().GetResult(); Log.Write("TEST UPDATE OK " + e.InstalledVersion); return 0; }
                catch (Exception ex) { Log.Write("TEST UPDATE REFUSED " + ex.Message); return 1; }
            }
            string? lang = null;
            while (true)
            {
                var wizard = new SetupForm(SetupForm.Mode.Install, lang: lang);
                Application.Run(wizard);
                if (wizard.RestartLanguage == null) return wizard.ResultCode;
                lang = wizard.RestartLanguage; // the user picked another language: same wizard, new texts
                L.Set(lang);
            }
        }
        catch (Exception e)
        {
            Log.Write("FATAL " + e);
            if (Array.Exists(args, a => a == "--screens" || a.StartsWith("--test-", StringComparison.Ordinal))) return 1; // no window in test runs
            MessageBox.Show(L.T("Ошибка установщика: ") + e.Message + L.T("\r\n\r\nЖурнал: ") + Log.Path, "Retypo", MessageBoxButtons.OK, MessageBoxIcon.Error);
            return 1;
        }
    }

    /// <summary>Headless install for automated tests (per-user only, nothing elevated).</summary>
    private static int TestInstall(string[] args)
    {
        var o = InstallOptions.Parse(args);
        o.Autostart = false;
        var e = new Engine { Step = (i, s, n) => Log.Write($"step {i} {s} {n}") };
        try
        {
            e.InstallAsync(o, userParts: true, System.Threading.CancellationToken.None).GetAwaiter().GetResult();
            Log.Write("TEST INSTALL OK " + e.InstalledVersion);
            return 0;
        }
        catch (Exception ex) { Log.Write("TEST INSTALL FAILED " + ex.Message); return 1; }
    }

    /// <summary>Downloads the .NET runtime installer and checks it (hash + Microsoft signature), without installing.</summary>
    private static int TestRuntime()
    {
        try
        {
            var d = DotNet.FindAsync(System.Threading.CancellationToken.None).GetAwaiter().GetResult();
            var path = Path.Combine(Path.GetTempPath(), "retypo-runtime-test.exe");
            Net.DownloadAsync(d.Url, path, 0, 400L * 1024 * 1024, (_, _) => { }, System.Threading.CancellationToken.None).GetAwaiter().GetResult();
            DotNet.Verify(path, d);
            Log.Write($"TEST RUNTIME OK {d.Version} {new FileInfo(path).Length} bytes, sha512 + Microsoft signature verified");
            // A tampered copy must be rejected.
            using (var f = new FileStream(path, FileMode.Open)) { f.Seek(-100, SeekOrigin.End); f.WriteByte(0x42); }
            try { DotNet.Verify(path, d); Log.Write("TEST RUNTIME TAMPER NOT DETECTED"); return 1; }
            catch (Exception ex) { Log.Write("TEST RUNTIME TAMPER DETECTED: " + ex.Message); }
            File.Delete(path);
            return 0;
        }
        catch (Exception ex) { Log.Write("TEST RUNTIME FAILED " + ex); return 1; }
    }

    /// <summary>Interface language Retypo already uses (for uninstall and updates), else like Windows.</summary>
    private static string? InstalledLanguage()
    {
        try
        {
            var path = Path.Combine(Sys.UserDataDir, "config.json");
            if (!File.Exists(path)) return null;
            var m = System.Text.RegularExpressions.Regex.Match(File.ReadAllText(path), "\"ui_language\"\\s*:\\s*\"(ru|uk|en)\"");
            return m.Success ? m.Groups[1].Value : null;
        }
        catch { return null; }
    }

    private static bool Has(string[] args, string a) => Array.IndexOf(args, a) >= 0;

    private static string? Arg(string[] args, string a)
    {
        int i = Array.IndexOf(args, a);
        return i >= 0 && i + 1 < args.Length ? args[i + 1] : null;
    }

    private static int Update(string[] args)
    {
        var dir = Arg(args, "--apply-update") ?? "";
        int.TryParse(Arg(args, "--pid"), out int pid);
        if (!Sys.IsAdmin() && !CanWrite(AppDomain.CurrentDomain.BaseDirectory))
            return Relaunch(args, elevate: true) ? 0 : 1;
        var form = new SetupForm(SetupForm.Mode.Update) { UpdateDir = dir, UpdatePid = pid };
        Application.Run(form);
        return form.ResultCode;
    }

    private static int Uninstall(string[] args)
    {
        // The copy this uninstaller belongs to (its own folder) wins: never remove another install by mistake.
        var info = Sys.FindInstalled(AppDomain.CurrentDomain.BaseDirectory) ?? Sys.FindInstalled();
        var dir = (Arg(args, "--dir") ?? info?.Dir ?? AppDomain.CurrentDomain.BaseDirectory).TrimEnd('\\');
        var scope = Arg(args, "--scope") switch { "user" => Scope.User, "machine" => Scope.Machine, _ => info?.Scope ?? Scope.Machine };
        bool quiet = Has(args, "--quiet");
        bool fromTemp = Has(args, "--from-temp");
        bool needAdmin = scope == Scope.Machine && !Sys.IsAdmin();

        // The uninstaller lives in the folder it deletes: run a temporary copy instead.
        if (!fromTemp)
        {
            var temp = Path.Combine(Path.GetTempPath(), "RetypoUninstall-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(temp);
            var copy = Path.Combine(temp, "RetypoSetup.exe");
            File.Copy(Process.GetCurrentProcess().MainModule!.FileName, copy, true);
            var a = $"--uninstall --from-temp --dir \"{dir}\" --scope {(scope == Scope.User ? "user" : "machine")}" + (quiet ? " --quiet" : "");
            try
            {
                var p = Process.Start(new ProcessStartInfo(copy, a) { UseShellExecute = true, Verb = needAdmin ? "runas" : "" });
                if (quiet) { p?.WaitForExit(); return p?.ExitCode ?? 1; }
                return 0;
            }
            catch (Win32Exception e) when (e.NativeErrorCode == 1223)
            {
                try { Directory.Delete(temp, true); } catch { }
                return 1;
            }
        }
        if (needAdmin) return Relaunch(args, elevate: true) ? 0 : 1;

        if (quiet)
        {
            try
            {
                new Engine().UninstallAsync(dir, scope, removeData: false).GetAwaiter().GetResult();
                SetupForm.ScheduleSelfDelete();
                return 0;
            }
            catch { return 1; }
        }
        var form = new SetupForm(SetupForm.Mode.Uninstall) { UninstallDir = dir, UninstallScope = scope, SelfDeleteOnExit = true };
        Application.Run(form);
        return form.ResultCode;
    }

    private static bool Relaunch(string[] args, bool elevate)
    {
        var line = string.Join(" ", Array.ConvertAll(args, a => a.IndexOf(' ') >= 0 || a.Length == 0 ? "\"" + a + "\"" : a));
        try
        {
            Process.Start(new ProcessStartInfo(Process.GetCurrentProcess().MainModule!.FileName, line) { UseShellExecute = true, Verb = elevate ? "runas" : "" });
            return true;
        }
        catch (Win32Exception) { return false; }
    }

    private static bool CanWrite(string dir)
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
}
