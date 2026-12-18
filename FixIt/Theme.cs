using System;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Windows.Forms;
using Microsoft.Win32;

namespace FixIt;

/// <summary>Light/dark colors that follow the Windows app theme.</summary>
internal sealed class Theme
{
    public bool Dark { get; }
    public Color Back { get; }     // window background
    public Color Surface { get; }  // inputs, cards
    public Color Nav { get; }      // sidebar
    public Color NavHover { get; }
    public Color Text { get; }
    public Color Muted { get; }
    public Color Border { get; }
    public Color Accent { get; }
    public Color AccentText => Color.White;
    public Color Good { get; }
    public Color Bad { get; }

    public static readonly Font Body = new("Segoe UI", 10f);
    public static readonly Font Small = new("Segoe UI", 9f);
    public static readonly Font Bold = new("Segoe UI Semibold", 10f);
    public static readonly Font Title = new("Segoe UI Semibold", 15f);
    public static readonly Font Section = new("Segoe UI Semibold", 11f);
    public static readonly Font NavFont = new("Segoe UI", 10.5f);

    private Theme(bool dark)
    {
        Dark = dark;
        if (dark)
        {
            Back = Color.FromArgb(32, 32, 32);
            Surface = Color.FromArgb(45, 45, 45);
            Nav = Color.FromArgb(26, 26, 26);
            NavHover = Color.FromArgb(50, 50, 50);
            Text = Color.FromArgb(240, 240, 240);
            Muted = Color.FromArgb(160, 160, 160);
            Border = Color.FromArgb(70, 70, 70);
            Accent = Color.FromArgb(46, 160, 67);
            Good = Color.FromArgb(87, 199, 111);
            Bad = Color.FromArgb(255, 123, 114);
        }
        else
        {
            Back = Color.FromArgb(249, 249, 249);
            Surface = Color.White;
            Nav = Color.FromArgb(238, 238, 238);
            NavHover = Color.FromArgb(225, 225, 225);
            Text = Color.FromArgb(27, 27, 27);
            Muted = Color.FromArgb(96, 96, 96);
            Border = Color.FromArgb(208, 208, 208);
            Accent = Color.FromArgb(31, 136, 61);
            Good = Color.FromArgb(26, 127, 55);
            Bad = Color.FromArgb(207, 34, 46);
        }
    }

    /// <summary>Tests can force a theme for screenshots.</summary>
    public static bool? Force { get; set; }

    public static Theme Current()
    {
        if (Force is bool forced) return new Theme(forced);
        try
        {
            using var k = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize");
            return new Theme(k?.GetValue("AppsUseLightTheme") is int v && v == 0);
        }
        catch
        {
            return new Theme(false);
        }
    }

    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int value, int size);

    /// <summary>Dark title bar on Windows 10 20H1+ / 11.</summary>
    public void ApplyTitleBar(Form f)
    {
        int v = Dark ? 1 : 0;
        try { DwmSetWindowAttribute(f.Handle, 20, ref v, sizeof(int)); } catch { /* older Windows */ }
    }

    /// <summary>Colors every control in the tree.</summary>
    public void Apply(Control root)
    {
        foreach (Control c in root.Controls)
        {
            switch (c)
            {
                case Button b when b.Tag is "primary":
                    b.FlatStyle = FlatStyle.Flat;
                    b.FlatAppearance.BorderSize = 0;
                    b.BackColor = Accent;
                    b.ForeColor = AccentText;
                    break;
                case Button b when b.Tag is "nav":
                    break; // styled by the form
                case Button b:
                    b.FlatStyle = FlatStyle.Flat;
                    b.FlatAppearance.BorderColor = Border;
                    b.BackColor = Surface;
                    b.ForeColor = Text;
                    break;
                case TextBox t:
                    t.BorderStyle = BorderStyle.FixedSingle;
                    t.BackColor = Surface;
                    t.ForeColor = Text;
                    break;
                case ComboBox cb:
                    cb.FlatStyle = FlatStyle.Flat;
                    cb.BackColor = Surface;
                    cb.ForeColor = Text;
                    break;
                case NumericUpDown n:
                    n.BorderStyle = BorderStyle.FixedSingle;
                    n.BackColor = Surface;
                    n.ForeColor = Text;
                    break;
                case ListBox lb:
                    lb.BorderStyle = BorderStyle.FixedSingle;
                    lb.BackColor = Surface;
                    lb.ForeColor = Text;
                    break;
                case CheckBox ch:
                    ch.ForeColor = Text;
                    if (Dark) ch.FlatStyle = FlatStyle.Flat;
                    break;
                case LinkLabel ll:
                    ll.LinkColor = Accent;
                    ll.ActiveLinkColor = Accent;
                    ll.VisitedLinkColor = Accent;
                    break;
                case Label l when l.Tag is "muted":
                    l.ForeColor = Muted;
                    break;
                case Label l when l.Tag is "status":
                    break; // colored when used
                case Label l:
                    l.ForeColor = Text;
                    break;
            }
            if (c.HasChildren) Apply(c);
        }
    }
}

/// <summary>Text box that records a key combination when you press it.</summary>
internal sealed class HotkeyBox : TextBox
{
    private string _value = "";

    public HotkeyBox()
    {
        ReadOnly = true;
        Cursor = Cursors.Hand;
        ShortcutsEnabled = false;
        TextAlign = HorizontalAlignment.Center;
    }

    public string Value
    {
        get => _value;
        set { _value = value; Text = Hotkey.Pretty(value); }
    }

    protected override void OnEnter(EventArgs e)
    {
        base.OnEnter(e);
        Text = "Нажмите сочетание…";
    }

    protected override void OnLeave(EventArgs e)
    {
        base.OnLeave(e);
        Text = Hotkey.Pretty(_value);
    }

    protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
    {
        // Catch every key (including Alt+... and F10) before the form uses it; plain Tab still moves focus.
        if (!Focused) return base.ProcessCmdKey(ref msg, keyData);
        if ((keyData & Keys.KeyCode) == Keys.Tab && (keyData & (Keys.Control | Keys.Alt)) == 0)
            return base.ProcessCmdKey(ref msg, keyData);
        Record(keyData);
        return true;
    }

    private void Record(Keys keyData)
    {
        var key = keyData & Keys.KeyCode;
        bool win = (Native.GetAsyncKeyState(Native.VK_LWIN) & 0x8000) != 0 || (Native.GetAsyncKeyState(Native.VK_RWIN) & 0x8000) != 0;
        var mods = new System.Collections.Generic.List<string>();
        if ((keyData & Keys.Control) != 0) mods.Add("ctrl");
        if ((keyData & Keys.Alt) != 0) mods.Add("alt");
        if ((keyData & Keys.Shift) != 0) mods.Add("shift");
        if (win) mods.Add("win");

        if (key is Keys.ControlKey or Keys.ShiftKey or Keys.Menu or Keys.LWin or Keys.RWin or Keys.None)
        {
            Text = mods.Count > 0 ? Hotkey.Pretty(string.Join("+", mods)) + "+…" : "Нажмите сочетание…";
            return;
        }
        var name = KeyName(key);
        bool isF = key is >= Keys.F1 and <= Keys.F24;
        if (name == null || (mods.Count == 0 && !isF) || (mods.Count == 1 && mods[0] == "shift" && !isF))
        {
            Text = "Нужен Ctrl, Alt или Win + клавиша";
            return;
        }
        mods.Add(name);
        Value = string.Join("+", mods);
        Parent?.SelectNextControl(this, true, true, true, true);
    }

    private static string? KeyName(Keys k)
    {
        if (k is >= Keys.A and <= Keys.Z) return ((char)('a' + (k - Keys.A))).ToString();
        if (k is >= Keys.D0 and <= Keys.D9) return ((char)('0' + (k - Keys.D0))).ToString();
        if (k is >= Keys.F1 and <= Keys.F24) return "f" + (k - Keys.F1 + 1);
        return k switch
        {
            Keys.Space => "space", Keys.Insert => "insert", Keys.Delete => "delete", Keys.Home => "home",
            Keys.End => "end", Keys.PageUp => "pageup", Keys.PageDown => "pagedown", Keys.Pause => "pause",
            Keys.Scroll => "scrolllock", Keys.Oemtilde => "`", Keys.OemMinus => "-", Keys.Oemplus => "=",
            Keys.OemOpenBrackets => "[", Keys.Oem6 => "]", Keys.Oem5 => "\\", Keys.Oem1 => ";", Keys.Oem7 => "'",
            Keys.Oemcomma => ",", Keys.OemPeriod => ".", Keys.OemQuestion => "/",
            _ => null,
        };
    }
}

/// <summary>"Start with Windows" through the HKCU Run key.</summary>
internal static class Startup
{
    private const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";

    public static bool IsEnabled
    {
        get
        {
            using var k = Registry.CurrentUser.OpenSubKey(RunKey);
            return k?.GetValue("FixIt") is string s && s.Contains(Environment.ProcessPath ?? "\0", StringComparison.OrdinalIgnoreCase);
        }
    }

    public static void Set(bool on)
    {
        using var k = Registry.CurrentUser.CreateSubKey(RunKey);
        if (on) k.SetValue("FixIt", $"\"{Environment.ProcessPath}\"");
        else k.DeleteValue("FixIt", false);
    }
}
