using System;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Windows.Forms;

namespace RetypoSetup;

/// <summary>RetypoSetup.exe --screens DIR: renders every page to PNG (for the README and checks). Touches nothing.</summary>
internal static class Screens
{
    public static int Render(string dir)
    {
        Directory.CreateDirectory(dir);
        void Shot(SetupForm.Mode mode, int page, string name, bool failed = false)
        {
            using (var f = new SetupForm(mode) { StartPosition = FormStartPosition.Manual, Location = new Point(-4000, -4000), Demo = true })
            {
                if (mode == SetupForm.Mode.Uninstall) f.UninstallDir = Sys.DefaultDir(Scope.Machine);
                f.Show();
                f.ShowDemo(page, failed);
                Application.DoEvents();
                using (var bmp = new Bitmap(f.ClientSize.Width, f.ClientSize.Height))
                {
                    f.DrawToBitmap(bmp, new Rectangle(Point.Empty, f.ClientSize));
                    // DrawToBitmap includes the border: render the client area instead.
                    using (var client = new Bitmap(f.ClientSize.Width, f.ClientSize.Height))
                    using (var g = Graphics.FromImage(client))
                    {
                        var origin = f.PointToScreen(Point.Empty);
                        int bx = origin.X - f.Left, by = origin.Y - f.Top;
                        using (var full = new Bitmap(f.Width, f.Height))
                        {
                            f.DrawToBitmap(full, new Rectangle(0, 0, f.Width, f.Height));
                            g.DrawImage(full, new Rectangle(0, 0, client.Width, client.Height), new Rectangle(bx, by, client.Width, client.Height), GraphicsUnit.Pixel);
                        }
                        client.Save(Path.Combine(dir, name + ".png"), ImageFormat.Png);
                    }
                }
                f.Close();
            }
        }
        string[] names = { "welcome", "license", "folder", "options", "progress", "done" };
        for (int i = 0; i < names.Length; i++) Shot(SetupForm.Mode.Install, i, $"setup_{i}_{names[i]}");
        Shot(SetupForm.Mode.Install, 5, "setup_6_failed", failed: true);
        Shot(SetupForm.Mode.Uninstall, 0, "uninstall_0");
        Shot(SetupForm.Mode.Update, 0, "update_0");
        Console.WriteLine("screens written to " + dir);
        return 0;
    }
}
