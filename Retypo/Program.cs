using System;
using System.Threading;
using System.Windows.Forms;

namespace Retypo;

internal static class Program
{
    /// <summary>Set by a second launch (shortcut, installer) to bring up the settings window.</summary>
    public const string ShowEventName = @"Local\Retypo-show";
    /// <summary>Set by the installer/uninstaller to close Retypo before replacing its files.</summary>
    public const string QuitEventName = @"Local\Retypo-quit";

    [STAThread]
    private static void Main(string[] args)
    {
        L.Set(null); // like Windows until the config is read
        using var mutex = new Mutex(false, @"Local\Retypo-hotkey-text-fixer");
        bool first;
        // Right after an update the old copy may still be closing: wait for it a little.
        try { first = mutex.WaitOne(Array.IndexOf(args, "--wait") >= 0 ? 15000 : 0); }
        catch (AbandonedMutexException) { first = true; }
        if (!first)
        {
            // Already running: open its window instead of starting a second copy.
            try { using var show = EventWaitHandle.OpenExisting(ShowEventName); show.Set(); }
            catch { MessageBox.Show(L.T("Retypo уже запущен: его значок в трее, возле часов."), "Retypo"); }
            return;
        }
        Application.SetHighDpiMode(HighDpiMode.PerMonitorV2);
        Application.EnableVisualStyles();
        Application.SetCompatibleTextRenderingDefault(false);
        Application.ThreadException += (_, e) => Log.Write("UI ERROR " + e.Exception);
        AppDomain.CurrentDomain.UnhandledException += (_, e) => Log.Write("FATAL " + e.ExceptionObject);
        Application.Run(new TrayApp());
    }
}
