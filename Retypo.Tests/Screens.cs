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
}
