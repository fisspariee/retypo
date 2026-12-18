using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using Retypo;

/// <summary>
/// --update-test: runs the app's updater against RETYPO_RELEASES (a local test server) and
/// RETYPO_EXE_DIR (a test install folder). Expects a newer signed release there.
/// </summary>
internal static class UpdateTest
{
    public static int Run()
    {
        int result = 1;
        var t = new Thread(() =>
        {
            var ui = new WindowsFormsSynchronizationContext();
            SynchronizationContext.SetSynchronizationContext(ui);
            var u = new Updater();
            u.Changed += () => Console.WriteLine($"  state {u.State} {u.Percent}% {u.Error}");
            Task.Run(async () =>
            {
                await u.CheckAsync();
                Console.WriteLine($"check: {u.State}, latest {u.Latest?.Version}");
                if (u.State != Updater.Phase.Available) return;
                await u.DownloadAsync();
                Console.WriteLine($"download: {u.State} {u.Error}");
                if (u.State != Updater.Phase.Ready) return;
                bool exit = u.Install();
                Console.WriteLine($"install: exit={exit} state={u.State} {u.Error}");
                result = exit ? 0 : 1;
            }).ContinueWith(_ => ui.Post(_ => Application.ExitThread(), null));
            Application.Run();
        });
        t.SetApartmentState(ApartmentState.STA);
        t.Start();
        t.Join();
        return result;
    }
}
