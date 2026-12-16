using System;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using Microsoft.Win32;

// A small now-playing strip that sits on the Windows taskbar. It is a window owned by the taskbar,
// so it stays above it without putting any code inside Explorer.
partial class Islet
{
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern IntPtr FindWindow(string cls, string title);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern IntPtr FindWindowEx(IntPtr parent, IntPtr after, string cls, string title);
    [DllImport("user32.dll")] static extern bool GetWindowRect(IntPtr h, out Edges r);
    struct Edges { public int Left, Top, Right, Bottom; }

    Window widget;
    IntPtr widgetOwner;
    readonly Border widgetCover = new Border(), widgetBody = new Border();
    readonly TextBlock widgetTitle = new TextBlock(), widgetLine = new TextBlock();
    Button widgetPlay;

    static int ExplorerSetting(string key, string name, int fallback)
    {
        using (var k = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\" + key))
        {
            var value = k == null ? null : k.GetValue(name);
            return value is int ? (int)value : fallback;
        }
    }

    // Creates, places or removes the strip to match the setting and the current taskbar.
    void EnsureWidget()
    {
        var screen = TargetScreen();
        placedOn = screen.DeviceName;
        var taskbar = TaskbarFor(screen);
        if (widget != null && (!prefs.InTaskbar || taskbar != widgetOwner))
        {
            widget.Close();
            widget = null;
        }
        if (prefs.InTaskbar && taskbar != IntPtr.Zero)
        {
            if (widget == null) CreateWidget(taskbar);
            PlaceWidget(taskbar);
        }
        PlaceIsland(taskbar);
    }

    void CreateWidget(IntPtr taskbar)
    {
        bool light = ExplorerSetting(@"Themes\Personalize", "SystemUsesLightTheme", 0) == 1;
        var ink = light ? Hex("#111114") : Ink;
        var dim = light ? Hex("#4A4A52") : Dim;

        if (widgetBody.Child == null)
        {
            var row = new DockPanel { Margin = new Thickness(6, 0, 4, 0) };
            widgetCover.Width = widgetCover.Height = 30; widgetCover.CornerRadius = new CornerRadius(8);
            widgetCover.Margin = new Thickness(0, 0, 8, 0);
            row.Children.Add(widgetCover);
            widgetPlay = IconButton("play", "Play or pause from the taskbar", 30, 16, () => MediaKey(0xB3));
            DockPanel.SetDock(widgetPlay, Dock.Right);
            row.Children.Add(widgetPlay);
            var words = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            widgetTitle.FontSize = 12; widgetTitle.FontWeight = FontWeights.SemiBold; widgetLine.FontSize = 11;
            widgetTitle.TextTrimming = widgetLine.TextTrimming = TextTrimming.CharacterEllipsis;
            words.Children.Add(widgetTitle); words.Children.Add(widgetLine);
            row.Children.Add(words);
            widgetBody.Child = row;
            widgetBody.CornerRadius = new CornerRadius(8);
            widgetBody.Background = Hex("#01000000"); // almost clear, but still catches the mouse
            widgetBody.MouseEnter += delegate { widgetBody.Background = Hex("#22808088"); intent.Start(); };
            widgetBody.MouseLeave += delegate { widgetBody.Background = Hex("#01000000"); intent.Stop(); };
            widgetBody.MouseLeftButtonUp += delegate { if (expanded) Expand(false); else OpenFor(6); };
            widgetBody.MouseWheel += (s, e) => { MediaKey((byte)(e.Delta > 0 ? 0xAF : 0xAE)); e.Handled = true; };
        }
        widgetTitle.Foreground = ink; widgetLine.Foreground = dim; widgetPlay.Foreground = ink;

        widget = new Window
        {
            Title = "Islet on the taskbar", WindowStyle = WindowStyle.None, AllowsTransparency = true,
            Background = Brushes.Transparent, ShowInTaskbar = false, ShowActivated = false, Topmost = true,
            ResizeMode = ResizeMode.NoResize, Width = 260, Height = 40, Content = widgetBody, FontFamily = FontFamily
        };
        widgetOwner = taskbar;
        var helper = new WindowInteropHelper(widget);
        helper.Owner = taskbar;
        var handle = helper.EnsureHandle();
        SetWindowLong(handle, -20, GetWindowLong(handle, -20) | 0x80 | 0x08000000); // tool window, never takes focus
        SetWindowDisplayAffinity(handle, prefs.Screenshots ? 0u : 0x11u);
        widget.AllowDrop = true;
        widget.DragEnter += OfferDrop;
        var created = widget;
        // Explorer restarting destroys the owner and this window with it; the next tick builds a new one.
        created.Closed += delegate { created.Content = null; if (widget == created) widget = null; };
        created.Show();
        UpdateWidget();
    }

    void PlaceWidget(IntPtr taskbar)
    {
        Edges bar, tray;
        if (!GetWindowRect(taskbar, out bar)) return;
        var source = PresentationSource.FromVisual(this);
        if (source == null) return;
        var toUnits = source.CompositionTarget.TransformFromDevice;
        double left = bar.Left * toUnits.M11, top = bar.Top * toUnits.M22;
        double tall = (bar.Bottom - bar.Top) * toUnits.M22;

        double x;
        if (ExplorerSetting(@"Explorer\Advanced", "TaskbarAl", 1) == 0)
        {
            // Icons on the left: sit just before the notification area.
            var area = FindWindowEx(taskbar, IntPtr.Zero, "TrayNotifyWnd", null);
            x = GetWindowRect(area, out tray) ? tray.Left * toUnits.M11 - 268 : bar.Right * toUnits.M11 - 470; // other monitors show only a clock
        }
        else x = left + (ExplorerSetting(@"Explorer\Advanced", "TaskbarDa", 1) == 1 ? 180 : 8); // clear of the Widgets button

        widget.Height = Math.Max(28, tall - 8);
        widget.Left = x;
        widget.Top = top + (tall - widget.Height) / 2;
    }

    // Docked means the island lives on the taskbar: nothing at the top, and it opens upwards.
    bool Docked { get { return prefs.InTaskbar && widget != null; } }

    void PlaceIsland(IntPtr taskbar)
    {
        var source = PresentationSource.FromVisual(this);
        if (source == null) return;
        var toUnits = source.CompositionTarget.TransformFromDevice;
        var toPixels = source.CompositionTarget.TransformToDevice;
        if (prefs.Monitor == "mouse" && expanded) return; // never jump away while in use
        var screen = TargetScreen();
        var all = screen.Bounds;
        double left = all.Left * toUnits.M11 + (all.Width * toUnits.M11 - Width) / 2, top = all.Top * toUnits.M22;
        Edges bar;
        bool docked = Docked && GetWindowRect(taskbar, out bar);
        if (docked)
        {
            var area = screen.WorkingArea;
            left = Math.Max(area.Left * toUnits.M11, Math.Min(area.Right * toUnits.M11 - Width, widget.Left + widget.Width / 2 - Width / 2));
            GetWindowRect(taskbar, out bar);
            top = bar.Top * toUnits.M22 - Height;
        }
        bool moved = Math.Abs(Left - left) > 0.5 || Math.Abs(Top - top) > 0.5
            || shell.VerticalAlignment != (docked ? VerticalAlignment.Bottom : VerticalAlignment.Top);
        if (!moved) return;
        Left = left; Top = top;
        shell.VerticalAlignment = docked ? VerticalAlignment.Bottom : VerticalAlignment.Top;
        shell.Margin = docked ? new Thickness(0, 0, 0, 8) : new Thickness(0, 8, 0, 0);
        glass.TopPill = !docked;
        glass.Move((int)(left * toPixels.M11), (int)(top * toPixels.M22));
        Paint();
    }

    bool OverWidget(int x, int y)
    {
        Edges r;
        return Docked && GetWindowRect(new WindowInteropHelper(widget).Handle, out r) && x >= r.Left && x <= r.Right && y >= r.Top - 12 && y <= r.Bottom;
    }

    void UpdateWidget()
    {
        if (widget == null) return;
        bool idle = title.Text == "Nothing is playing";
        widgetTitle.Text = timerEnd != null ? glance.Text : idle ? "Islet" : title.Text;
        widgetLine.Text = idle ? "Nothing is playing" : pillLine.Length > 0 ? pillLine : artist.Text;
        widgetCover.Background = cover.Background;
        ((Icon)widgetPlay.Content).Kind = playing ? "pause" : "play";
    }
}
