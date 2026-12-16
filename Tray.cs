using System;
using System.Windows;
using Forms = System.Windows.Forms;

// The icon in the notification area: open Islet, control the music, hide it, lock the strip, quit.
partial class Islet
{
    Forms.NotifyIcon tray;
    Forms.ContextMenuStrip trayMenu;
    bool silenced;

    void BuildTray()
    {
        var menu = trayMenu = new Forms.ContextMenuStrip();
        Func<string, Action, Forms.ToolStripMenuItem> item = (text, act) =>
        {
            var entry = new Forms.ToolStripMenuItem(text);
            entry.Click += delegate { act(); };
            menu.Items.Add(entry);
            return entry;
        };

        item("Open Islet", ShowIsland);
        menu.Items.Add(new Forms.ToolStripSeparator());
        item("Play or pause", () => MediaKey(0xB3));
        item("Next song", () => MediaKey(0xB0));
        item("Previous song", () => MediaKey(0xB1));
        menu.Items.Add(new Forms.ToolStripSeparator());
        var hide = item("Hide Islet", () => { silenced = !silenced; HideForFullscreen(); });
        var pin = item("Lock the taskbar strip", () => { prefs.WidgetLock = !prefs.WidgetLock; SavePrefs(); });
        var start = item("Start with Windows", () => SetStartWithWindows(!StartsWithWindows()));
        item("Settings", () => { ShowIsland(); OpenFor(60); GoTo(settingsPage); });
        menu.Items.Add(new Forms.ToolStripSeparator());
        item("Quit Islet", () => Application.Current.Shutdown());
        menu.Opening += delegate
        {
            hide.Checked = silenced;
            pin.Checked = prefs.WidgetLock; pin.Enabled = Docked;
            start.Checked = StartsWithWindows();
        };

        tray = new Forms.NotifyIcon { Text = "Islet", ContextMenuStrip = menu };
        try { tray.Icon = System.Drawing.Icon.ExtractAssociatedIcon(System.Reflection.Assembly.GetExecutingAssembly().Location); }
        catch (Exception) { tray.Icon = System.Drawing.SystemIcons.Application; }
        tray.MouseUp += (s, e) =>
        {
            if (e.Button != Forms.MouseButtons.Left) return;
            if (expanded) Expand(false); else ShowIsland();
        };
        tray.Visible = true;
        // An icon left behind in the tray would linger until the mouse passes over it.
        Application.Current.Exit += delegate { tray.Visible = false; tray.Dispose(); };
    }

    // Opens the island even if it was hidden from the tray or because nothing is playing.
    void ShowIsland()
    {
        silenced = false;
        HideForFullscreen();
        OpenFor(8);
    }

    // The tooltip carries what is playing, so a glance at the tray answers it.
    void UpdateTray()
    {
        if (tray == null) return;
        var now = title.Text == "Nothing is playing" ? "Islet" : "Islet: " + title.Text + " by " + artist.Text;
        if (now.Length > 63) now = now.Substring(0, 60) + "...";
        if (tray.Text != now) tray.Text = now;
    }
}
