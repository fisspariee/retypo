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
    /// <summary>
    /// Saves the window as it looks on Windows 11: its content under a plain title bar, rounded corners and a soft shadow.
    /// (DrawToBitmap of an off-screen window paints the old classic frame, so the frame is drawn here instead.)
    /// </summary>
    private static void Shot(Form f, string path)
    {
        using var full = new Bitmap(f.Width, f.Height);
        f.DrawToBitmap(full, new Rectangle(0, 0, f.Width, f.Height));
        var origin = f.PointToScreen(Point.Empty);
        int bx = origin.X - f.Left, by = origin.Y - f.Top;
        int cw = f.ClientSize.Width, ch = f.ClientSize.Height;
        var t = Theme.Current();
        float k = f.DeviceDpi / 96f;
        int bar = (int)(32 * k), m = (int)(28 * k), rad = (int)(8 * k);
        int ww = cw, wh = ch + bar;
        using var outBmp = new Bitmap(ww + 2 * m, wh + 2 * m, PixelFormat.Format32bppArgb);
        using var g = Graphics.FromImage(outBmp);
        g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
        g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.AntiAliasGridFit;
        g.Clear(Color.Transparent);
        var win = new Rectangle(m, m, ww, wh);
        // shadow: rounded rectangles, each a little larger and fainter
        for (int i = m; i > 0; i -= Math.Max(1, (int)k))
        {
            int a = (int)(34 * Math.Pow(1 - i / (double)m, 2.2));
            using var sp = Theme.Rounded(new RectangleF(win.X - i, win.Y - i + i / 3f, win.Width + 2 * i, win.Height + 2 * i), rad + i);
            using var sb = new SolidBrush(Color.FromArgb(Math.Max(1, a / 3), 0, 0, 0));
            g.FillPath(sb, sp);
        }
        using var winPath = Theme.Rounded(new RectangleF(win.X, win.Y, win.Width, win.Height), rad);
        g.SetClip(winPath);
        using (var b = new SolidBrush(t.Sidebar)) g.FillRectangle(b, win.X, win.Y, win.Width, bar);
        g.DrawImage(full, new Rectangle(win.X, win.Y + bar, cw, ch), new Rectangle(bx, by, cw, ch), GraphicsUnit.Pixel);
        // title bar: icon, title, caption buttons
        AppIcon.Draw(g, new RectangleF(win.X + 12 * k, win.Y + 8 * k, 16 * k, 16 * k), true);
        using (var font = new Font("Segoe UI", 9f * k, GraphicsUnit.Point))
        using (var tb = new SolidBrush(t.Text))
            g.DrawString(f.Text, font, tb, win.X + 38 * k, win.Y + 8 * k);
        using (var pen = new Pen(t.Text, Math.Max(1f, k)))
        {
            float cy = win.Y + bar / 2f, x = win.Right - 23 * k;
            g.DrawLine(pen, x - 5 * k, cy - 5 * k, x + 5 * k, cy + 5 * k); g.DrawLine(pen, x - 5 * k, cy + 5 * k, x + 5 * k, cy - 5 * k); // close
            x -= 46 * k;
            g.DrawRectangle(pen, x - 5 * k, cy - 5 * k, 10 * k, 10 * k); // maximize
            x -= 46 * k;
            g.DrawLine(pen, x - 5 * k, cy, x + 5 * k, cy); // minimize
        }
        g.ResetClip();
        using (var border = new Pen(t.Dark ? Color.FromArgb(60, 255, 255, 255) : Color.FromArgb(40, 0, 0, 0), 1)) g.DrawPath(border, winPath);
        outBmp.Save(path, ImageFormat.Png);
    }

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
                    var path = Path.Combine(dir, $"{(dark ? "dark" : "light")}_{i}.png");
                    Shot(f, path);
                    Console.WriteLine(path);
                }
                // AI page with the first provider opened in the editor.
                f.ShowPage(SettingsForm.PageAi);
                f.ExpandProvider(0);
                Application.DoEvents();
                {
                    var path = Path.Combine(dir, $"{(dark ? "dark" : "light")}_1_editor.png");
                    Shot(f, path);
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
