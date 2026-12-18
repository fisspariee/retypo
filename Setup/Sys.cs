using Retypo;
using System;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.ComTypes;
using System.Security.Principal;
using System.Text;
using System.Threading;
using Microsoft.Win32;

namespace RetypoSetup;

/// <summary>Installer log in %TEMP%\RetypoSetup.log (no personal data).</summary>
internal static class Log
{
    public static readonly string Path = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "RetypoSetup.log");
    private static readonly object Lock = new object();

    public static void Write(string msg)
    {
        try { lock (Lock) File.AppendAllText(Path, $"{DateTime.Now:yyyy-MM-dd HH:mm:ss} [{Process.GetCurrentProcess().Id}] {msg}{Environment.NewLine}"); }
        catch { /* never fail because of the log */ }
    }
}

internal enum Scope { Machine, User }

/// <summary>What Windows knows about an installed Retypo (from Apps &amp; features).</summary>
internal sealed class InstalledInfo
{
    public Scope Scope;
    public string Dir = "";
    public string Version = "";
}

internal static class Sys
{
    public const string AppName = "Retypo";
    public const string Publisher = "fisspariee";
    private const string UninstallKey = @"Software\Microsoft\Windows\CurrentVersion\Uninstall\Retypo";
    private const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";

    public static bool IsAdmin()
    {
        using (var id = WindowsIdentity.GetCurrent())
            return new WindowsPrincipal(id).IsInRole(WindowsBuiltInRole.Administrator);
    }

    public static string DefaultDir(Scope s) => s == Scope.Machine
        ? System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), AppName)
        : System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Programs", AppName);

    public static string UserDataDir => System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), AppName);
    public static string UserCacheDir => System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), AppName);

    /// <summary>The installed copy (machine first). With <paramref name="atDir"/>: only the one installed in that folder.</summary>
    public static InstalledInfo? FindInstalled(string? atDir = null)
    {
        foreach (var (hive, scope) in new[] { (Registry.LocalMachine, Scope.Machine), (Registry.CurrentUser, Scope.User) })
        {
            try
            {
                using (var k = RegistryKey.OpenBaseKey(hive == Registry.LocalMachine ? RegistryHive.LocalMachine : RegistryHive.CurrentUser, RegistryView.Registry64)
                           .OpenSubKey(UninstallKey))
                {
                    if (k?.GetValue("InstallLocation") is string dir && dir.Length > 0 &&
                        (atDir == null || string.Equals(dir.TrimEnd('\\'), atDir.TrimEnd('\\'), StringComparison.OrdinalIgnoreCase)))
                        return new InstalledInfo { Scope = scope, Dir = dir.TrimEnd('\\'), Version = k.GetValue("DisplayVersion") as string ?? "" };
                }
            }
            catch { /* no access */ }
        }
        return null;
    }

    private static RegistryKey Hive(Scope s) =>
        RegistryKey.OpenBaseKey(s == Scope.Machine ? RegistryHive.LocalMachine : RegistryHive.CurrentUser, RegistryView.Registry64);

    public static void WriteUninstallEntry(Scope s, string dir, string version)
    {
        using (var k = Hive(s).CreateSubKey(UninstallKey))
        {
            var setup = System.IO.Path.Combine(dir, Retypo.Updates.ReleaseManifest.SetupExe);
            k!.SetValue("DisplayName", AppName);
            k.SetValue("DisplayVersion", version);
            k.SetValue("Publisher", Publisher);
            k.SetValue("DisplayIcon", System.IO.Path.Combine(dir, Retypo.Updates.ReleaseManifest.AppExe) + ",0");
            k.SetValue("InstallLocation", dir);
            // Name the folder and scope: with both a per-user and an all-users copy, each entry removes only its own.
            var target = $"--dir \"{dir.TrimEnd('\\')}\" --scope {(s == Scope.Machine ? "machine" : "user")}";
            k.SetValue("UninstallString", $"\"{setup}\" --uninstall {target}");
            k.SetValue("QuietUninstallString", $"\"{setup}\" --uninstall {target} --quiet");
            k.SetValue("URLInfoAbout", "https://github.com/" + Retypo.Updates.ReleaseManifest.Repo);
            k.SetValue("HelpLink", "https://github.com/" + Retypo.Updates.ReleaseManifest.Repo);
            k.SetValue("InstallDate", DateTime.Now.ToString("yyyyMMdd"));
            k.SetValue("NoModify", 1, RegistryValueKind.DWord);
            k.SetValue("NoRepair", 1, RegistryValueKind.DWord);
            k.SetValue("EstimatedSize", (int)(DirSize(dir) / 1024), RegistryValueKind.DWord);
        }
    }

    public static void SetUninstallVersion(Scope s, string version)
    {
        using (var k = Hive(s).OpenSubKey(UninstallKey, true)) k?.SetValue("DisplayVersion", version);
    }

    public static void DeleteUninstallEntry(Scope s)
    {
        try { Hive(s).DeleteSubKeyTree(UninstallKey, false); } catch (Exception e) { Log.Write("uninstall key: " + e.Message); }
    }

    public static void SetAutostart(string exe, bool on)
    {
        using (var k = Registry.CurrentUser.CreateSubKey(RunKey))
        {
            if (on) k!.SetValue(AppName, $"\"{exe}\"");
            else k!.DeleteValue(AppName, false);
        }
    }

    /// <summary>Removes the autostart entry if it points into this folder.</summary>
    public static void RemoveAutostart(string dir)
    {
        try
        {
            using (var k = Registry.CurrentUser.OpenSubKey(RunKey, true))
                if (k?.GetValue(AppName) is string v && v.IndexOf(dir, StringComparison.OrdinalIgnoreCase) >= 0) k.DeleteValue(AppName, false);
        }
        catch (Exception e) { Log.Write("autostart: " + e.Message); }
    }

    public static string StartMenuDir(Scope s) => Environment.GetFolderPath(s == Scope.Machine
        ? Environment.SpecialFolder.CommonPrograms : Environment.SpecialFolder.Programs);

    public static string DesktopDir(Scope s) => Environment.GetFolderPath(s == Scope.Machine
        ? Environment.SpecialFolder.CommonDesktopDirectory : Environment.SpecialFolder.DesktopDirectory);

    public static long DirSize(string dir)
    {
        long n = 0;
        try { foreach (var f in Directory.GetFiles(dir)) n += new FileInfo(f).Length; } catch { }
        return n;
    }

    /// <summary>Closes a running Retypo from this folder: asks politely first, then ends the process.</summary>
    public static void StopRetypo(string dir)
    {
        try { using (var ev = EventWaitHandle.OpenExisting(@"Local\Retypo-quit")) ev.Set(); }
        catch { /* not running */ }
        var deadline = DateTime.Now.AddSeconds(5);
        while (DateTime.Now < deadline)
        {
            var procs = Find(dir);
            if (procs.Length == 0) return;
            foreach (var p in procs) p.Dispose();
            Thread.Sleep(200);
        }
        foreach (var p in Find(dir))
        {
            try { Log.Write("killing Retypo " + p.Id); p.Kill(); p.WaitForExit(3000); } catch (Exception e) { Log.Write("kill: " + e.Message); }
            p.Dispose();
        }
    }

    private static Process[] Find(string dir)
    {
        var list = new System.Collections.Generic.List<Process>();
        foreach (var p in Process.GetProcessesByName("Retypo"))
        {
            try
            {
                var path = p.MainModule?.FileName ?? "";
                if (path.StartsWith(dir.TrimEnd('\\') + "\\", StringComparison.OrdinalIgnoreCase)) { list.Add(p); continue; }
            }
            catch { list.Add(p); continue; } // can't read the path (other user / elevation): treat as ours
            p.Dispose();
        }
        return list.ToArray();
    }

    /// <summary>Starts a program as the normal user even from an elevated installer (via Explorer).</summary>
    public static void StartAsUser(string exe)
    {
        if (Environment.GetEnvironmentVariable("RETYPO_NO_LAUNCH") == "1") { Log.Write("not starting (test): " + exe); return; }
        try
        {
            if (IsAdmin()) Process.Start(new ProcessStartInfo("explorer.exe", $"\"{exe}\"") { UseShellExecute = false });
            else Process.Start(new ProcessStartInfo(exe) { UseShellExecute = false, WorkingDirectory = System.IO.Path.GetDirectoryName(exe) });
        }
        catch (Exception e) { Log.Write("start: " + e.Message); }
    }

    /// <summary>Is the folder a sensible place to install into?</summary>
    public static string? CheckDir(string dir)
    {
        if (dir.Length < 4 || !System.IO.Path.IsPathRooted(dir)) return L.T("Укажите полный путь к папке, например C:\\Program Files\\Retypo");
        if (dir.IndexOfAny(System.IO.Path.GetInvalidPathChars()) >= 0) return L.T("В пути есть недопустимые символы");
        var full = System.IO.Path.GetFullPath(dir).TrimEnd('\\');
        if (full.Length <= 3) return L.T("Нельзя ставить в корень диска — выберите папку");
        foreach (var bad in new[] { Environment.SpecialFolder.Windows, Environment.SpecialFolder.System, Environment.SpecialFolder.ProgramFiles,
                     Environment.SpecialFolder.ProgramFilesX86, Environment.SpecialFolder.UserProfile, Environment.SpecialFolder.DesktopDirectory })
            if (string.Equals(full, Environment.GetFolderPath(bad).TrimEnd('\\'), StringComparison.OrdinalIgnoreCase))
                return L.T("Это системная папка — выберите отдельную папку для Retypo");
        if (Directory.Exists(full))
        {
            var files = Directory.GetFileSystemEntries(full);
            bool ours = File.Exists(System.IO.Path.Combine(full, Retypo.Updates.ReleaseManifest.AppExe));
            if (files.Length > 0 && !ours) return L.T("Папка не пустая — выберите пустую или новую папку");
        }
        return null;
    }

    public static bool IsUnderUserProfile(string dir) =>
        System.IO.Path.GetFullPath(dir).StartsWith(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile) + "\\", StringComparison.OrdinalIgnoreCase);

    public static long FreeSpace(string dir)
    {
        try { return new DriveInfo(System.IO.Path.GetPathRoot(System.IO.Path.GetFullPath(dir))!).AvailableFreeSpace; }
        catch { return -1; }
    }

    public static string Mb(long bytes) => (bytes / 1048576.0).ToString(bytes < 10 * 1048576 ? "0.0" : "0") + L.T(" МБ");
}

/// <summary>Creates .lnk shortcuts through the shell's IShellLink.</summary>
internal static class ShellLink
{
    [ComImport, Guid("00021401-0000-0000-C000-000000000046")] private class CShellLink { }

    [ComImport, InterfaceType(ComInterfaceType.InterfaceIsIUnknown), Guid("000214F9-0000-0000-C000-000000000046")]
    private interface IShellLinkW
    {
        void GetPath([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder f, int cch, IntPtr fd, int flags);
        void GetIDList(out IntPtr ppidl);
        void SetIDList(IntPtr pidl);
        void GetDescription([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder name, int cch);
        void SetDescription([MarshalAs(UnmanagedType.LPWStr)] string name);
        void GetWorkingDirectory([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder dir, int cch);
        void SetWorkingDirectory([MarshalAs(UnmanagedType.LPWStr)] string dir);
        void GetArguments([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder args, int cch);
        void SetArguments([MarshalAs(UnmanagedType.LPWStr)] string args);
        void GetHotkey(out short hotkey);
        void SetHotkey(short hotkey);
        void GetShowCmd(out int cmd);
        void SetShowCmd(int cmd);
        void GetIconLocation([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder path, int cch, out int icon);
        void SetIconLocation([MarshalAs(UnmanagedType.LPWStr)] string path, int icon);
        void SetRelativePath([MarshalAs(UnmanagedType.LPWStr)] string path, int reserved);
        void Resolve(IntPtr hwnd, int flags);
        void SetPath([MarshalAs(UnmanagedType.LPWStr)] string file);
    }

    public static void Create(string lnk, string target, string description)
    {
        var link = (IShellLinkW)new CShellLink();
        try
        {
            link.SetPath(target);
            link.SetWorkingDirectory(Path.GetDirectoryName(target)!);
            link.SetDescription(description);
            link.SetIconLocation(target, 0);
            Directory.CreateDirectory(Path.GetDirectoryName(lnk)!);
            ((IPersistFile)link).Save(lnk, true);
        }
        finally { Marshal.FinalReleaseComObject(link); }
    }
}
