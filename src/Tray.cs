using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Forms;

/// <summary>The icon next to the clock. Its dot shows the state, a click opens and hides the window.</summary>
sealed class Tray : IDisposable
{
    public static readonly Color Green = Color.FromArgb(0x76, 0xB9, 0x00), Gray = Color.FromArgb(0x9A, 0x9E, 0xA8),
        Yellow = Color.FromArgb(0xF0, 0xB2, 0x32), Red = Color.FromArgb(0xF0, 0x69, 0x6B);

    readonly NotifyIcon icon = new NotifyIcon();
    readonly Icon plain;
    readonly Dictionary<Color, Icon> icons = new Dictionary<Color, Icon>();
    string status = "";

    /// <param name="fill">Adds the program's own entries each time the menu opens, so they are always up to date.</param>
    public Tray(Icon plain, Action click, Action<ContextMenuStrip> fill)
    {
        this.plain = plain;
        var menu = new ContextMenuStrip();
        menu.Opening += (s, e) =>
        {
            menu.Items.Clear();
            menu.Items.Add(new ToolStripMenuItem(status) { Enabled = false });
            menu.Items.Add(new ToolStripSeparator());
            fill(menu);
            e.Cancel = false;
        };
        icon.ContextMenuStrip = menu;
        icon.MouseClick += (s, e) => { if (e.Button == MouseButtons.Left) click(); };
        icon.BalloonTipClicked += (s, e) => click();
    }

    public void Set(Color color, string text)
    {
        status = text;
        // Windows allows 63 characters here.
        icon.Text = text.Length > 63 ? text.Substring(0, 62) + "…" : text;
        if (!icons.ContainsKey(color)) icons[color] = Draw(color);
        if (icon.Icon != icons[color]) icon.Icon = icons[color];
        icon.Visible = true;
    }

    public void Tell(string title, string text) { icon.ShowBalloonTip(6000, title, text, ToolTipIcon.None); }

    public static ToolStripMenuItem Item(string text, bool on, bool enabled, Action click)
    {
        var item = new ToolStripMenuItem(text) { Checked = on, Enabled = enabled };
        item.Click += (s, e) => click();
        return item;
    }

    Icon Draw(Color color)
    {
        using (var picture = new Bitmap(32, 32))
        {
            using (var g = Graphics.FromImage(picture))
            {
                g.SmoothingMode = SmoothingMode.AntiAlias;
                g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                using (var image = plain.ToBitmap()) g.DrawImage(image, 0, 0, 32, 32);
                using (var edge = new SolidBrush(Color.FromArgb(0x1B, 0x1C, 0x1F))) g.FillEllipse(edge, 13, 13, 19, 19);
                using (var dot = new SolidBrush(color)) g.FillEllipse(dot, 15.5f, 15.5f, 14, 14);
            }
            // There are only four of these, so they are left for Windows to free when the program ends.
            return Icon.FromHandle(picture.GetHicon());
        }
    }

    public void Dispose()
    {
        icon.Visible = false;
        icon.Dispose();
    }
}

/// <summary>Only one copy runs. Another start opens the window of the first, and the installer can close it.</summary>
static class Instance
{
    [DllImport("user32.dll")] static extern bool AllowSetForegroundWindow(int process);
    static Mutex mutex;
    static EventWaitHandle show, exit;

    public static bool IsFirst(string name, Action onShow, Action onExit)
    {
        bool first;
        mutex = new Mutex(true, name, out first);
        show = new EventWaitHandle(false, EventResetMode.AutoReset, name + "-Show");
        if (!first)
        {
            AllowSetForegroundWindow(-1);
            show.Set();
            return false;
        }
        exit = new EventWaitHandle(false, EventResetMode.AutoReset, name + "-Exit");
        ThreadPool.RegisterWaitForSingleObject(show, (s, late) => onShow(), null, -1, false);
        ThreadPool.RegisterWaitForSingleObject(exit, (s, late) => onExit(), null, -1, true);
        return true;
    }

    /// <summary>False if no copy is running that knows how to do this.</summary>
    public static bool AskToExit(string name)
    {
        EventWaitHandle other;
        if (!EventWaitHandle.TryOpenExisting(name + "-Exit", out other)) return false;
        using (other) return other.Set();
    }
}
