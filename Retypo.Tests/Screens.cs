using System;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Linq;
using System.Threading;
using System.Windows.Forms;
using Retypo;

/// <summary>Renders every settings page to PNG off-screen, without taking focus.</summary>
internal static class Screens
{
    public static void Render(string dir, string configPath)
    {
        Directory.CreateDirectory(dir);
        var th = new Thread(() =>
        {
            Application.SetHighDpiMode(HighDpiMode.SystemAware);
            Application.EnableVisualStyles();
            var cfg = File.Exists(configPath) ? AppConfig.Load(configPath) : new AppConfig();
            foreach (var p in cfg.Providers.Where(p => p.HasKey)) p.ApiKey = new string('x', 40); // never render real keys

            foreach (var dark in new[] { false, true })
            {
                Theme.Force = dark;
                using var f = new SettingsForm(cfg, stats: Stats.Demo())
                {
                    NoActivate = true, ShowInTaskbar = false, DisableSave = true,
                    StartPosition = FormStartPosition.Manual, Location = new Point(-4000, -4000),
                };
                f.Show();
                for (int i = 0; i < f.PageCount; i++)
                {
                    f.ShowPage(i);
                    Application.DoEvents();
                    using var bmp = new Bitmap(f.Width, f.Height);
                    f.DrawToBitmap(bmp, new Rectangle(0, 0, f.Width, f.Height));
                    var path = Path.Combine(dir, $"{(dark ? "dark" : "light")}_{i}.png");
                    bmp.Save(path, ImageFormat.Png);
                    Console.WriteLine(path);
                }
                // AI page with the first provider opened in the editor.
                f.ShowPage(SettingsForm.PageAi);
                f.ExpandProvider(0);
                Application.DoEvents();
                using (var bmp = new Bitmap(f.Width, f.Height))
                {
                    f.DrawToBitmap(bmp, new Rectangle(0, 0, f.Width, f.Height));
                    var path = Path.Combine(dir, $"{(dark ? "dark" : "light")}_1_editor.png");
                    bmp.Save(path, ImageFormat.Png);
                    Console.WriteLine(path);
                }
                f.Close();
            }
        });
        th.SetApartmentState(ApartmentState.STA);
        th.Start();
        th.Join();
    }

    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern IntPtr SendMessage(IntPtr h, int msg, IntPtr w, IntPtr l);

    /// <summary>Long exclusions list: the page must scroll with the mouse wheel over a card, a text box or the header.</summary>
    public static int ScrollTest()
    {
        int bad = 0;
        var th = new Thread(() =>
        {
            Application.SetHighDpiMode(HighDpiMode.SystemAware);
            var cfg = new AppConfig();
            for (int i = 0; i < 40; i++) cfg.ExcludedApps.Add($"app{i:00}.exe");
            using var f = new SettingsForm(cfg, stats: Stats.Demo())
            {
                NoActivate = true, ShowInTaskbar = false, DisableSave = true,
                StartPosition = FormStartPosition.Manual, Location = new Point(-4000, -4000),
            };
            f.Show();
            foreach (var page in new[] { SettingsForm.PageExcluded, SettingsForm.PageGeneral, SettingsForm.PageAbout })
            {
                f.ShowPage(page);
                Application.DoEvents();
                var stack = All(f).OfType<ScrollableControl>().First(c => c.Visible && c.GetType().Name == "StackPanel");
                foreach (var target in new Control[] { stack.Controls.Cast<Control>().Last(c => c.Visible), (Control?)All(stack).OfType<TextBoxBase>().FirstOrDefault() ?? stack })
                {
                    stack.AutoScrollPosition = new Point(0, 0);
                    Application.DoEvents();
                    var pt = target.PointToScreen(new Point(5, 5));
                    SendMessage(target.Handle, 0x020A, (IntPtr)(-120 << 16), (IntPtr)((pt.Y << 16) | (pt.X & 0xFFFF)));
                    Application.DoEvents();
                    int y = -stack.AutoScrollPosition.Y;
                    bool canScroll = stack.DisplayRectangle.Height > stack.ClientSize.Height;
                    bool ok = !canScroll || y > 0;
                    if (!ok) bad++;
                    Console.WriteLine($"[{(ok ? "OK" : "FAIL")}] page {page} wheel over {target.GetType().Name}: scrollable={canScroll} moved={y}px");
                }
            }
            f.Close();
        });
        th.SetApartmentState(ApartmentState.STA);
        th.Start();
        th.Join();
        return bad;
    }

    private static System.Collections.Generic.IEnumerable<Control> All(Control c)
    {
        foreach (Control x in c.Controls) { yield return x; foreach (var y in All(x)) yield return y; }
    }
}
