using System;
using System.Threading;
using System.Windows.Forms;

namespace Retypo;

internal static class Program
{
    [STAThread]
    private static void Main()
    {
        using var mutex = new Mutex(true, @"Local\Retypo-hotkey-text-fixer", out bool first);
        if (!first)
        {
            MessageBox.Show("Retypo is already running. Look for the green F in the tray.", "Retypo");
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
