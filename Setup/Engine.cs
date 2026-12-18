using Retypo;
using System;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using Retypo.Updates;

namespace RetypoSetup;

/// <summary>Choices made in the wizard; passed on the command line to the elevated copy.</summary>
internal sealed class InstallOptions
{
    public Scope Scope = Scope.Machine;
    public string Dir = Sys.DefaultDir(Scope.Machine);
    public bool Desktop = true, Autostart = true, Run = true;
    public string UpdateMode = "ask";
    /// <summary>Interface language picked in the installer ("" = like Windows).</summary>
    public string Lang = "";

    public string ToArgs() =>
        $"--dir \"{Dir.TrimEnd('\\')}\" --scope {(Scope == Scope.Machine ? "machine" : "user")} --desktop {(Desktop ? 1 : 0)} --update {UpdateMode}" + (Lang.Length > 0 ? " --lang " + Lang : "");

    public static InstallOptions Parse(string[] args)
    {
        var o = new InstallOptions();
        for (int i = 0; i + 1 < args.Length; i++)
        {
            switch (args[i])
            {
                case "--dir": o.Dir = args[++i]; break;
                case "--scope": o.Scope = args[++i] == "user" ? Scope.User : Scope.Machine; break;
                case "--desktop": o.Desktop = args[++i] == "1"; break;
                case "--update": o.UpdateMode = args[++i] is "auto" or "off" ? args[i] : "ask"; break;
                case "--lang": o.Lang = args[++i] is "ru" or "uk" or "en" ? args[i] : ""; break;
            }
        }
        return o;
    }
}

/// <summary>The actual work: install, update, uninstall. Runs off the UI thread and reports steps.</summary>
internal sealed class Engine
{
    /// <summary>(step, state, note)</summary>
    public Action<int, StepList.State, string?> Step = (_, _, _) => { };
    /// <summary>Overall percent of the current step's download (0..100).</summary>
    public Action<int> Percent = _ => { };

    public static string[] InstallSteps => new[]
    {
        L.T("Последняя версия Retypo"), ".NET 10 Desktop Runtime", L.T("Скачиваю Retypo"), L.T("Устанавливаю в папку"), L.T("Ярлыки и меню «Пуск»"),
    };

    public static string[] UninstallSteps => new[]
    {
        L.T("Закрываю Retypo"), L.T("Удаляю файлы программы"), L.T("Удаляю ярлыки и записи Windows"), L.T("Удаляю настройки и ключи"),
    };

    public static string[] UpdateSteps => new[]
    {
        L.T("Проверяю подпись обновления"), L.T("Закрываю Retypo"), L.T("Заменяю файлы"), L.T("Запускаю новую версию"),
    };

    public string? InstalledVersion { get; private set; }

    // ------------------------------------------------------------ install
    /// <param name="userParts">Also do the per-user parts (autostart, update choice). False in the elevated copy:
    /// the non-elevated installer does them for the real user afterwards.</param>
    public async Task InstallAsync(InstallOptions o, bool userParts, CancellationToken ct)
    {
        var work = Path.Combine(Path.GetTempPath(), "RetypoSetup-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(work);
        int step = 0;
        try
        {
            // 0. Signed release description
            Step(0, StepList.State.Running, null);
            var m = await Net.LatestReleaseAsync(ct).ConfigureAwait(false);
            Step(0, StepList.State.Done, L.F("версия {0}, подпись разработчика верна", m.Version.ToString(3)));
            Log.Write("release " + m.Version.ToString(3));

            // 1. .NET runtime
            step = 1;
            Step(1, StepList.State.Running, L.T("проверяю…"));
            if (DotNet.IsInstalled()) Step(1, StepList.State.Skipped, L.T("уже установлен"));
            else await InstallRuntimeAsync(work, ct).ConfigureAwait(false);

            // 2. Download Retypo
            step = 2;
            Step(2, StepList.State.Running, null);
            long total = 0, done = 0;
            foreach (var f in m.Files) total += f.Size;
            foreach (var f in m.Files)
            {
                var part = Path.Combine(work, f.Name);
                long before = done;
                int last = -1;
                await Net.DownloadAsync(m.AssetUrl(f.Name), part, f.Size, ReleaseManifest.MaxFileBytes, (got, _) =>
                {
                    int pct = (int)((before + got) * 100 / Math.Max(1, total));
                    if (pct == last) return;
                    last = pct;
                    Percent(pct);
                    Step(2, StepList.State.Running, L.F("{0} из {1}", Sys.Mb(before + got), Sys.Mb(total)));
                }, ct).ConfigureAwait(false);
                ReleaseManifest.CheckFile(f, part);
                done += f.Size;
            }
            Step(2, StepList.State.Done, L.F("{0}, контрольные суммы совпали", Sys.Mb(total)));

            // 3. Copy into the folder (from here on, no cancelling)
            step = 3;
            ct.ThrowIfCancellationRequested();
            Step(3, StepList.State.Running, o.Dir);
            Sys.StopRetypo(o.Dir);
            Directory.CreateDirectory(o.Dir);
            foreach (var f in m.Files) PutFile(f, Path.Combine(work, f.Name), o.Dir);
            if (m.Find(ReleaseManifest.SetupExe) == null) // older release without the installer: keep this one
                File.Copy(Process.GetCurrentProcess().MainModule!.FileName, Path.Combine(o.Dir, ReleaseManifest.SetupExe), true);
            Step(3, StepList.State.Done, o.Dir);

            // 4. Shortcuts, Apps & features, per-user choices
            step = 4;
            Step(4, StepList.State.Running, null);
            var exe = Path.Combine(o.Dir, ReleaseManifest.AppExe);
            ShellLink.Create(Path.Combine(Sys.StartMenuDir(o.Scope), "Retypo.lnk"), exe, L.T("Исправляет раскладку, опечатки и пунктуацию"));
            var desk = Path.Combine(Sys.DesktopDir(o.Scope), "Retypo.lnk");
            if (o.Desktop) ShellLink.Create(desk, exe, "Retypo");
            else if (File.Exists(desk)) File.Delete(desk);
            Sys.WriteUninstallEntry(o.Scope, o.Dir, m.Version.ToString(3));
            if (userParts) ApplyUserChoices(o);
            InstalledVersion = m.Version.ToString(3);
            Step(4, StepList.State.Done, null);
            Percent(100);
            Log.Write("installed to " + o.Dir);
        }
        catch (Exception e)
        {
            Log.Write($"install failed at step {step}: {e}");
            Step(step, StepList.State.Failed, Friendly(e));
            throw;
        }
        finally
        {
            try { Directory.Delete(work, true); } catch { /* temp */ }
        }
    }

    /// <summary>Autostart and the update choice belong to the user who runs Retypo.</summary>
    public static void ApplyUserChoices(InstallOptions o)
    {
        var exe = Path.Combine(o.Dir, ReleaseManifest.AppExe);
        try
        {
            if (o.Autostart) Sys.SetAutostart(exe, true);
            else Sys.RemoveAutostart(o.Dir); // never touch another copy's autostart entry
        }
        catch (Exception e) { Log.Write("autostart: " + e.Message); }
        try
        {
            Directory.CreateDirectory(Sys.UserDataDir);
            File.WriteAllText(Path.Combine(Sys.UserDataDir, "setup.txt"), "update_mode=" + o.UpdateMode + "\n" + (o.Lang.Length > 0 ? "ui_language=" + o.Lang + "\n" : ""));
        }
        catch (Exception e) { Log.Write("setup.txt: " + e.Message); }
    }

    private async Task InstallRuntimeAsync(string work, CancellationToken ct)
    {
        var d = await DotNet.FindAsync(ct).ConfigureAwait(false);
        var path = Path.Combine(work, "windowsdesktop-runtime-" + d.Version + "-win-x64.exe");
        int last = -1;
        await Net.DownloadAsync(d.Url, path, 0, 400L * 1024 * 1024, (got, total) =>
        {
            int pct = total > 0 ? (int)(got * 100 / total) : (int)(got >> 20);
            if (pct == last) return;
            last = pct;
            if (total > 0) Percent(pct);
            Step(1, StepList.State.Running, total > 0 ? L.F("скачиваю {0} из {1}", Sys.Mb(got), Sys.Mb(total)) : L.F("скачиваю {0}", Sys.Mb(got)));
        }, ct).ConfigureAwait(false);
        Step(1, StepList.State.Running, L.T("проверяю подпись Microsoft…"));
        DotNet.Verify(path, d);
        Step(1, StepList.State.Running, L.F("устанавливаю {0}…", d.Version));
        int code = await Task.Run(() =>
        {
            var psi = new ProcessStartInfo(path, "/install /quiet /norestart") { UseShellExecute = true };
            if (!Sys.IsAdmin()) psi.Verb = "runas"; // the runtime is installed for the whole PC
            try
            {
                using (var p = Process.Start(psi)!)
                {
                    p.WaitForExit();
                    return p.ExitCode;
                }
            }
            catch (Win32Exception e) when (e.NativeErrorCode == 1223) { return 1602; }
        }, ct).ConfigureAwait(false);
        Log.Write(".NET installer exit code " + code);
        if (code == 1602) throw new OperationCanceledException(L.T("Установка .NET отменена — без него Retypo не запустится"));
        if (code != 0 && code != 3010 && code != 1641) throw new InvalidOperationException(L.F("установщик .NET завершился с кодом {0}", code));
        if (!DotNet.IsInstalled()) throw new InvalidOperationException(L.T(".NET не появился после установки"));
        Step(1, StepList.State.Done, L.F("установлен {0}", d.Version) + (code == 3010 ? L.T(" (Windows попросит перезагрузку позже)") : ""));
    }

    /// <summary>
    /// Puts a verified file into the install folder: copies it in as .new, checks it again there
    /// (the folder only admins can change, if it's Program Files), then swaps it with the old one.
    /// </summary>
    private static void PutFile(ReleaseFile f, string src, string dir)
    {
        var target = Path.Combine(dir, f.Name);
        var fresh = target + ".new";
        var old = target + ".old";
        File.Copy(src, fresh, true);
        ReleaseManifest.CheckFile(f, fresh);
        if (File.Exists(old)) try { File.Delete(old); } catch { old = target + "." + Guid.NewGuid().ToString("N").Substring(0, 6) + ".old"; }
        if (File.Exists(target)) File.Move(target, old); // a running exe (e.g. this installer) can be renamed
        File.Move(fresh, target);
        try { if (File.Exists(old)) File.Delete(old); } catch { /* removed on next start */ }
    }

    // ------------------------------------------------------------ update (elevated, from the installed copy)
    public async Task ApplyUpdateAsync(string updateDir, int pid)
    {
        var dir = AppDomain.CurrentDomain.BaseDirectory.TrimEnd('\\');
        int step = 0;
        try
        {
            Step(0, StepList.State.Running, null);
            if (!File.Exists(Path.Combine(dir, ReleaseManifest.AppExe))) throw new InvalidOperationException(L.T("RetypoSetup.exe запущен не из папки Retypo"));
            var m = ReleaseManifest.Verify(File.ReadAllBytes(Path.Combine(updateDir, ReleaseManifest.ManifestName)),
                                           File.ReadAllBytes(Path.Combine(updateDir, ReleaseManifest.SignatureName)));
            var current = ReleaseManifest.Norm(Version.Parse(FileVersionInfo.GetVersionInfo(Path.Combine(dir, ReleaseManifest.AppExe)).FileVersion ?? "0.0.0"));
            if (m.Version <= current) throw new InvalidDataException(L.F("версия {0} не новее установленной {1}", m.Version.ToString(3), current.ToString(3)));
            Step(0, StepList.State.Done, $"{current.ToString(3)} → {m.Version.ToString(3)}");

            step = 1;
            Step(1, StepList.State.Running, null);
            await Task.Run(() =>
            {
                try { using (var p = Process.GetProcessById(pid)) p.WaitForExit(15000); } catch { /* already gone */ }
                Sys.StopRetypo(dir);
            }).ConfigureAwait(false);
            Step(1, StepList.State.Done, null);

            step = 2;
            Step(2, StepList.State.Running, null);
            foreach (var f in m.Files)
            {
                var src = Path.Combine(updateDir, f.Name);
                if (!File.Exists(src))
                {
                    if (f.Name == ReleaseManifest.AppExe) throw new FileNotFoundException(L.T("нет скачанного Retypo.exe"));
                    continue; // unchanged file wasn't downloaded
                }
                PutFile(f, src, dir);
            }
            var info = Sys.FindInstalled();
            if (info != null && string.Equals(info.Dir, dir, StringComparison.OrdinalIgnoreCase)) Sys.SetUninstallVersion(info.Scope, m.Version.ToString(3));
            Step(2, StepList.State.Done, null);
            InstalledVersion = m.Version.ToString(3);

            step = 3;
            Step(3, StepList.State.Running, null);
            Sys.StartAsUser(Path.Combine(dir, ReleaseManifest.AppExe));
            Step(3, StepList.State.Done, null);
            Log.Write("updated to " + InstalledVersion);
        }
        catch (Exception e)
        {
            Log.Write($"update failed at step {step}: {e}");
            Step(step, StepList.State.Failed, Friendly(e));
            if (step >= 1) Sys.StartAsUser(Path.Combine(dir, ReleaseManifest.AppExe)); // bring the old (or new) copy back
            throw;
        }
    }

    // ------------------------------------------------------------ uninstall
    public async Task UninstallAsync(string dir, Scope scope, bool removeData)
    {
        int step = 0;
        try
        {
            await Task.Run(() =>
            {
                Step(0, StepList.State.Running, null);
                Sys.StopRetypo(dir);
                Step(0, StepList.State.Done, null);

                step = 1;
                Step(1, StepList.State.Running, dir);
                var left = new System.Collections.Generic.List<string>();
                foreach (var pattern in new[] { "Retypo.exe", "RetypoSetup.exe", "*.old", "*.new", "*.tmp" })
                    foreach (var f in SafeFiles(dir, pattern))
                        if (!DeleteWithRetry(f)) left.Add(f);
                // Only remove the folder if nothing of the user's is left in it.
                try { if (Directory.Exists(dir) && Directory.GetFileSystemEntries(dir).Length == 0) Directory.Delete(dir); }
                catch (Exception e) { Log.Write("rmdir: " + e.Message); }
                if (left.Count > 0) DeleteLater(left, dir); // e.g. the uninstaller that started us is still closing
                Step(1, StepList.State.Done, null);

                step = 2;
                Step(2, StepList.State.Running, null);
                foreach (var s in new[] { Scope.Machine, Scope.User })
                    foreach (var lnk in new[] { Path.Combine(Sys.StartMenuDir(s), "Retypo.lnk"), Path.Combine(Sys.DesktopDir(s), "Retypo.lnk") })
                        try { if (File.Exists(lnk)) File.Delete(lnk); } catch (Exception e) { Log.Write("lnk: " + e.Message); }
                Sys.RemoveAutostart(dir);
                Sys.DeleteUninstallEntry(scope);
                Step(2, StepList.State.Done, null);

                step = 3;
                if (removeData)
                {
                    Step(3, StepList.State.Running, null);
                    foreach (var d in new[] { Sys.UserDataDir, Sys.UserCacheDir })
                        try { if (Directory.Exists(d)) Directory.Delete(d, true); } catch (Exception e) { Log.Write("data: " + e.Message); }
                    Step(3, StepList.State.Done, null);
                }
                else Step(3, StepList.State.Skipped, L.T("оставлены в ") + Sys.UserDataDir);
            }).ConfigureAwait(false);
            Log.Write("uninstalled from " + dir);
        }
        catch (Exception e)
        {
            Log.Write($"uninstall failed at step {step}: {e}");
            Step(step, StepList.State.Failed, Friendly(e));
            throw;
        }
    }

    private static bool DeleteWithRetry(string f)
    {
        for (int i = 0; i < 10; i++)
        {
            try { File.Delete(f); return true; }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Thread.Sleep(300); }
        }
        Log.Write("still in use, deleting later: " + f);
        return false;
    }

    /// <summary>Removes files that were in use a few seconds after this process exits.</summary>
    private static void DeleteLater(System.Collections.Generic.List<string> files, string dir)
    {
        var cmd = "ping 127.0.0.1 -n 5 > nul";
        foreach (var f in files) cmd += $" & del /f /q \"{f}\"";
        cmd += $" & rd \"{dir}\"";
        try
        {
            Process.Start(new ProcessStartInfo("cmd.exe", "/c " + cmd)
                { CreateNoWindow = true, UseShellExecute = false, WindowStyle = ProcessWindowStyle.Hidden });
        }
        catch (Exception e) { Log.Write("delete later: " + e.Message); }
    }

    private static string[] SafeFiles(string dir, string pattern)
    {
        try { return Directory.Exists(dir) ? Directory.GetFiles(dir, pattern) : new string[0]; }
        catch { return new string[0]; }
    }

    public static string Friendly(Exception e) => e switch
    {
        OperationCanceledException o when o.Message != new OperationCanceledException().Message => o.Message, // our own reason
        OperationCanceledException => L.T("отменено"),
        System.Net.Http.HttpRequestException h when h.Message.Contains("404") => L.T("релиз не найден на GitHub"),
        System.Net.Http.HttpRequestException => L.T("нет связи с сервером"),
        UnauthorizedAccessException => L.T("нет доступа к папке — нужны права администратора"),
        IOException io when io.HResult == unchecked((int)0x80070020) => L.T("файл занят другой программой"),
        _ => e.Message,
    };
}
