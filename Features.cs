using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net.NetworkInformation;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using Forms = System.Windows.Forms;

// Monitor choice, hiding for fullscreen apps, the file shelf, system readings, lock keys and the wheel.
partial class Islet
{
    [DllImport("user32.dll")] static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr h, out uint process);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int GetClassName(IntPtr h, StringBuilder name, int size);
    [DllImport("user32.dll")] static extern short GetKeyState(int key);
    [DllImport("kernel32.dll")] static extern bool GetSystemTimes(out long idle, out long kernel, out long user);
    [DllImport("kernel32.dll")] static extern bool GlobalMemoryStatusEx(ref MemoryState state);

    [StructLayout(LayoutKind.Sequential)]
    struct MemoryState
    {
        public uint Length, Load;
        public ulong TotalPhysical, FreePhysical, TotalPage, FreePage, TotalVirtual, FreeVirtual, FreeExtended;
    }

    // ---------- monitors ----------

    readonly UniformGrid screenRow = new UniformGrid { Margin = new Thickness(0, 0, 0, 6) };

    Forms.Screen TargetScreen()
    {
        if (prefs.Monitor == "mouse" && expanded)
            return Forms.Screen.AllScreens.FirstOrDefault(s => s.DeviceName == placedOn) ?? Forms.Screen.PrimaryScreen;
        if (prefs.Monitor == "mouse") return Forms.Screen.FromPoint(Forms.Cursor.Position);
        return Forms.Screen.AllScreens.FirstOrDefault(s => s.DeviceName == prefs.Monitor) ?? Forms.Screen.PrimaryScreen;
    }

    // The taskbar on that monitor. Zero when Windows shows no taskbar there.
    IntPtr TaskbarFor(Forms.Screen screen)
    {
        if (screen.Primary) return FindWindow("Shell_TrayWnd", null);
        var bar = IntPtr.Zero;
        while ((bar = FindWindowEx(IntPtr.Zero, bar, "Shell_SecondaryTrayWnd", null)) != IntPtr.Zero)
        {
            Edges r;
            if (GetWindowRect(bar, out r) && screen.Bounds.IntersectsWith(System.Drawing.Rectangle.FromLTRB(r.Left, r.Top, r.Right, r.Bottom))) return bar;
        }
        return IntPtr.Zero;
    }

    string placedOn = "";

    // With "follow mouse" the island moves over once it is closed and the pointer is on another monitor.
    void FollowMouse()
    {
        if (prefs.Monitor != "mouse" || expanded || moving || banner != None) return;
        if (Forms.Screen.FromPoint(Forms.Cursor.Position).DeviceName != placedOn) EnsureWidget();
    }

    void BuildScreens()
    {
        var screens = Forms.Screen.AllScreens.OrderBy(s => s.Bounds.X).ThenBy(s => s.Bounds.Y).ToList();
        screenRow.Children.Clear();
        screenRow.Visibility = screens.Count > 1 ? Visibility.Visible : Visibility.Collapsed;
        screenRow.Columns = screens.Count + 1;
        for (int i = 0; i < screens.Count; i++)
        {
            var screen = screens[i];
            string name = screens.Count == 2 ? (i == 0 ? "Left screen" : "Right screen") : "Screen " + (i + 1);
            if (screen.Primary) name += " (main)";
            bool chosen = prefs.Monitor == screen.DeviceName || (prefs.Monitor == "" && screen.Primary);
            screenRow.Children.Add(ScreenButton(name, screen.DeviceName, chosen));
        }
        screenRow.Children.Add(ScreenButton("Follow mouse", "mouse", prefs.Monitor == "mouse"));
    }

    Button ScreenButton(string name, string value, bool chosen)
    {
        var button = Btn(name, () =>
        {
            holdUntil = DateTime.Now.AddSeconds(4); // the island may jump away from the pointer
            prefs.Monitor = value;
            ApplyPrefs();
            BuildScreens();
        });
        button.Margin = new Thickness(2, 0, 2, 0);
        button.Background = chosen ? (Brush)accent : Raised;
        button.Foreground = chosen ? Surface : Ink;
        Label(button, name + (chosen ? ", selected" : ""));
        button.ToolTip = null;
        return button;
    }

    // ---------- fullscreen apps ----------

    bool FullscreenInFront()
    {
        var window = GetForegroundWindow();
        if (window == IntPtr.Zero) return false;
        var name = new StringBuilder(64);
        GetClassName(window, name, name.Capacity);
        var kind = name.ToString();
        if (kind == "Progman" || kind == "WorkerW" || kind == "Shell_TrayWnd" || kind == "XamlExplorerHostIslandWindow") return false;
        uint owner;
        GetWindowThreadProcessId(window, out owner);
        if (owner == Process.GetCurrentProcess().Id) return false;
        Edges r;
        if (!GetWindowRect(window, out r)) return false;
        var all = TargetScreen().Bounds;
        if (r.Left > all.Left || r.Top > all.Top || r.Right < all.Right || r.Bottom < all.Bottom) return false;
        // A maximised window with a title bar is ordinary work, not a game or a film.
        return (GetWindowLong(window, -16) & 0x00C00000) != 0x00C00000;
    }

    void HideForFullscreen()
    {
        bool idle = prefs.HideIdle && title.Text == "Nothing is playing" && timerEnd == null && banner == None;
        bool hide = !expanded && (silenced || idle || (prefs.HideFullscreen && FullscreenInFront()));
        Opacity = hide ? 0 : 1;
        // The taskbar is gone in a fullscreen game, so the strip that sits on it goes too.
        if (widget != null) widget.Opacity = hide ? 0 : 1;
    }

    // ---------- file shelf ----------

    readonly List<string> shelf = new List<string>();
    readonly Border shelfBox = new Border();
    readonly WrapPanel shelfFiles = new WrapPanel();
    Point dragFrom;

    void BuildShelf(Panel page)
    {
        shelfBox.Background = Card; shelfBox.CornerRadius = new CornerRadius(14);
        shelfBox.Margin = new Thickness(0, 8, 0, 0); shelfBox.Padding = new Thickness(6, 4, 6, 4);
        shelfBox.Child = shelfFiles;
        page.Children.Add(shelfBox);
        ShowShelf();

        AllowDrop = true;
        DragEnter += OfferDrop;
        DragOver += OfferDrop;
        Drop += (s, e) =>
        {
            var files = e.Data.GetData(DataFormats.FileDrop) as string[];
            if (prefs.Shelf && files != null) AddToShelf(files);
            e.Handled = true;
        };
    }

    void OfferDrop(object sender, DragEventArgs e)
    {
        bool take = prefs.Shelf && e.Data.GetDataPresent(DataFormats.FileDrop);
        // Only the path is remembered: nothing is moved or copied until it is dragged out again.
        e.Effects = take ? DragDropEffects.Copy : DragDropEffects.None;
        e.Handled = true;
        if (!take) return;
        holdUntil = DateTime.Now.AddSeconds(3);
        if (!expanded) Expand(true);
    }

    void AddToShelf(string[] files)
    {
        foreach (var file in files.Reverse())
        {
            shelf.Remove(file);
            shelf.Insert(0, file);
        }
        if (shelf.Count > 6) shelf.RemoveRange(6, shelf.Count - 6);
        ShowShelf();
        Refit();
    }

    void ShowShelf()
    {
        shelfBox.Visibility = prefs.Shelf ? Visibility.Visible : Visibility.Collapsed;
        shelfFiles.Children.Clear();
        if (shelf.Count == 0)
        {
            var hint = Text("Drop files here, drag them out later", 12, Dim);
            hint.Margin = new Thickness(6, 4, 6, 4);
            shelfFiles.Children.Add(hint);
        }
        foreach (var item in shelf)
        {
            var path = item;
            var row = new DockPanel();
            var icon = new Icon("copy", 13);
            icon.Margin = new Thickness(0, 0, 6, 0);
            row.Children.Add(icon);
            row.Children.Add(new TextBlock { Text = System.IO.Path.GetFileName(path.TrimEnd('\\')), TextTrimming = TextTrimming.CharacterEllipsis });
            var chip = Btn(row, () => ShowInFolder(path));
            chip.MaxWidth = 163; chip.Margin = new Thickness(2);
            Label(chip, "Shelf file " + System.IO.Path.GetFileName(path));
            chip.ToolTip = path + "\nDrag it out, click to show it in its folder, right-click to remove it.";
            chip.PreviewMouseLeftButtonDown += (s, e) => dragFrom = e.GetPosition(this);
            chip.PreviewMouseMove += (s, e) =>
            {
                if (e.LeftButton != MouseButtonState.Pressed) return;
                var at = e.GetPosition(this);
                if (Math.Abs(at.X - dragFrom.X) < SystemParameters.MinimumHorizontalDragDistance &&
                    Math.Abs(at.Y - dragFrom.Y) < SystemParameters.MinimumVerticalDragDistance) return;
                DragDrop.DoDragDrop(chip, new DataObject(DataFormats.FileDrop, new[] { path }), DragDropEffects.Copy);
            };
            chip.MouseRightButtonUp += delegate { shelf.Remove(path); ShowShelf(); Refit(); };
            shelfFiles.Children.Add(chip);
        }
    }

    // Shows the file rather than opening it, so a click never runs anything.
    void ShowInFolder(string path)
    {
        if (!File.Exists(path) && !Directory.Exists(path)) { shelf.Remove(path); ShowShelf(); Refit(); return; }
        Process.Start("explorer.exe", "/select,\"" + path + "\"");
    }

    // ---------- system readings ----------

    readonly UniformGrid statsRow = new UniformGrid { Columns = 4, Margin = new Thickness(4, 10, 4, 0) };
    readonly TextBlock cpuText = Text("...", 13, Ink), ramText = Text("...", 13, Ink), downText = Text("...", 13, Ink), upText = Text("...", 13, Ink);
    long lastIdle, lastBusy, lastIn, lastOut;
    DateTime lastReading;

    void BuildStats(Panel page)
    {
        foreach (var pair in new[] { new { Name = "CPU", Value = cpuText }, new { Name = "Memory", Value = ramText },
            new { Name = "Download", Value = downText }, new { Name = "Upload", Value = upText } })
        {
            var cell = new StackPanel();
            cell.Children.Add(Text(pair.Name, 11, Dim));
            cell.Children.Add(pair.Value);
            statsRow.Children.Add(cell);
        }
        statsRow.Visibility = prefs.Stats ? Visibility.Visible : Visibility.Collapsed;
        page.Children.Add(statsRow);
    }

    // Read once a second, and only while the island is open.
    void ReadStats()
    {
        if (!prefs.Stats || !expanded || DateTime.Now - lastReading < TimeSpan.FromSeconds(1)) return;
        var seconds = (DateTime.Now - lastReading).TotalSeconds;
        lastReading = DateTime.Now;

        long idle, kernel, user;
        if (GetSystemTimes(out idle, out kernel, out user))
        {
            long busy = kernel + user; // kernel time already includes idle
            if (lastBusy != 0 && busy > lastBusy) cpuText.Text = Math.Round(100.0 * (1 - (double)(idle - lastIdle) / (busy - lastBusy))) + "%";
            lastIdle = idle; lastBusy = busy;
        }
        var memory = new MemoryState { Length = (uint)Marshal.SizeOf(typeof(MemoryState)) };
        if (GlobalMemoryStatusEx(ref memory)) ramText.Text = memory.Load + "%";

        long received = 0, sent = 0;
        try
        {
            foreach (var card in NetworkInterface.GetAllNetworkInterfaces())
            {
                // Only adapters with a gateway, so virtual switches are not counted twice.
                if (card.OperationalStatus != OperationalStatus.Up || card.NetworkInterfaceType == NetworkInterfaceType.Loopback
                    || card.GetIPProperties().GatewayAddresses.Count == 0) continue;
                var traffic = card.GetIPv4Statistics();
                received += traffic.BytesReceived; sent += traffic.BytesSent;
            }
        }
        catch (NetworkInformationException) { downText.Text = upText.Text = "n/a"; return; }
        // A gap longer than a few seconds would average in the time the island was closed.
        if (seconds < 3)
        {
            downText.Text = Rate((received - lastIn) / seconds);
            upText.Text = Rate((sent - lastOut) / seconds);
        }
        lastIn = received; lastOut = sent;
    }

    static string Rate(double bytes)
    {
        bytes = Math.Max(0, bytes);
        return bytes >= 1048576 ? (bytes / 1048576).ToString("0.0") + " MB/s" : Math.Round(bytes / 1024) + " KB/s";
    }

    // ---------- Caps Lock and Num Lock ----------

    bool? capsWas, numWas;

    void WatchLockKeys()
    {
        bool caps = (GetKeyState(0x14) & 1) != 0, num = (GetKeyState(0x90) & 1) != 0;
        string news = capsWas != null && caps != capsWas ? "Caps Lock " + (caps ? "on" : "off")
            : numWas != null && num != numWas ? "Num Lock " + (num ? "on" : "off") : null;
        capsWas = caps; numWas = num;
        if (news == null) return;
        hudKey.Text = news;
        ShowBanner(Keys);
    }

    // ---------- wheel and middle click ----------

    void WatchPointer()
    {
        MouseWheel += (s, e) => { MediaKey((byte)(e.Delta > 0 ? 0xAF : 0xAE)); e.Handled = true; };
        MouseDown += (s, e) => { if (e.ChangedButton == MouseButton.Middle) MediaKey(0xB3); };
    }

    // Over the timer the wheel adds or removes a minute, so any length can be set.
    void Wheel(int delta)
    {
        var now = DateTime.Now;
        var end = (timerEnd ?? now).AddMinutes(delta > 0 ? 1 : -1);
        if (end <= now.AddSeconds(1))
        {
            timerEnd = null;
            timerText.Text = "00:00"; timerText.Foreground = Dim; timerNote.Text = "Pick a length";
        }
        else timerEnd = end;
        Refresh();
    }
}
