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
    StackPanel widgetWords;
    DockPanel widgetRow;
    bool widgetDragging, widgetPressed, widgetHot, widgetLight;
    int dragFromX, dragFromOffset;
    readonly Border widgetTrack = new Border(), widgetFill = new Border();
    readonly ScaleTransform widgetScale = new ScaleTransform(0, 1);
    string[] widgetFlash;
    string widgetShown;
    DateTime widgetFlashEnd;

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
        // A taskbar on the side has no room for a strip: the island stays at the top.
        if (taskbar != IntPtr.Zero && Vertical(taskbar)) taskbar = IntPtr.Zero;
        barOnTop = taskbar != IntPtr.Zero && AtTop(taskbar, screen);
        if (widget != null && (!prefs.InTaskbar || taskbar != widgetOwner))
        {
            widget.Close();
            widget = null;
        }
        if (prefs.InTaskbar && taskbar != IntPtr.Zero)
        {
            if (widget == null) CreateWidget(taskbar);
            ApplyWidgetLook();
            PlaceWidget(taskbar);
        }
        PlaceIsland(taskbar);
    }

    void BuildWidgetBody()
    {
        if (widgetBody.Child != null) return;
        var row = widgetRow = new DockPanel { Margin = new Thickness(6, 0, 4, 0) };
        widgetCover.Width = widgetCover.Height = 30;
        widgetCover.Margin = new Thickness(0, 0, 8, 0);
        row.Children.Add(widgetCover);
        widgetPlay = IconButton("play", "Play or pause from the taskbar", 30, 16, () => MediaKey(0xB3));
        DockPanel.SetDock(widgetPlay, Dock.Right);
        row.Children.Add(widgetPlay);
        var words = widgetWords = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        widgetTitle.FontWeight = FontWeights.SemiBold;
        widgetTitle.TextTrimming = widgetLine.TextTrimming = TextTrimming.CharacterEllipsis;
        words.Children.Add(widgetTitle); words.Children.Add(widgetLine);
        row.Children.Add(words);

        widgetTrack.Height = 2; widgetTrack.CornerRadius = new CornerRadius(1); widgetTrack.ClipToBounds = true;
        widgetTrack.VerticalAlignment = VerticalAlignment.Bottom; widgetTrack.Margin = new Thickness(12, 0, 12, 3);
        widgetTrack.IsHitTestVisible = false;
        widgetFill.Background = accent; widgetFill.RenderTransformOrigin = new Point(0, 0.5); widgetFill.RenderTransform = widgetScale;
        widgetTrack.Child = widgetFill;
        var layers = new Grid();
        layers.Children.Add(row); layers.Children.Add(widgetTrack);

        widgetBody.Child = layers;
        widgetBody.BorderThickness = new Thickness(1);
        widgetBody.MouseEnter += delegate { widgetHot = true; PaintWidget(); StartIntent(); };
        widgetBody.MouseLeave += delegate { widgetHot = false; PaintWidget(); intent.Stop(); };
        widgetBody.MouseLeftButtonDown += WidgetDown;
        widgetBody.MouseMove += WidgetMove;
        widgetBody.MouseLeftButtonUp += WidgetUp;
        widgetBody.MouseRightButtonUp += WidgetLockToggle;
        widgetBody.MouseWheel += (s, e) => { MediaKey((byte)(e.Delta > 0 ? 0xAF : 0xAE)); e.Handled = true; };
    }

    void CreateWidget(IntPtr taskbar)
    {
        BuildWidgetBody();
        ApplyWidgetLook();

        widget = new Window
        {
            Title = "Islet on the taskbar", WindowStyle = WindowStyle.None, AllowsTransparency = true,
            Background = Brushes.Transparent, ShowInTaskbar = false, ShowActivated = false, Topmost = true,
            ResizeMode = ResizeMode.NoResize, Width = prefs.WidgetWidth, Height = 40, Content = widgetBody, FontFamily = FontFamily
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

        double right = bar.Right * toUnits.M11;
        var area = FindWindowEx(taskbar, IntPtr.Zero, "TrayNotifyWnd", null);
        double trayLeft = GetWindowRect(area, out tray) ? tray.Left * toUnits.M11 : right - 210; // other monitors show only a clock
        double startEdge = left + (ExplorerSetting(@"Explorer\Advanced", "TaskbarDa", 1) == 1 ? 180 : 8); // clear of the Widgets button
        double w = prefs.WidgetWidth;

        double x;
        switch (prefs.WidgetAnchor)
        {
            case "left": x = startEdge; break;
            case "center": x = (left + right - w) / 2; break;
            case "right": x = trayLeft - w - 8; break;
            default:
                // Icons on the left leave the middle free; centred icons leave the left edge free.
                x = ExplorerSetting(@"Explorer\Advanced", "TaskbarAl", 1) == 0 ? trayLeft - w - 8 : startEdge;
                break;
        }
        double wanted = x + prefs.WidgetOffset;
        x = Math.Max(left, Math.Min(right - w, wanted));
        prefs.WidgetOffset += (int)Math.Round(x - wanted); // keeps a dragged strip from being pushed off the taskbar

        widget.Width = w;
        widget.Height = Math.Max(28, tall - 8);
        widget.Left = x;
        widget.Top = top + (tall - widget.Height) / 2;
    }

    void ApplyWidgetLook()
    {
        if (widgetBody.Child == null) return;
        // Read again each time so a switch between light and dark Windows reaches the strip.
        widgetLight = ExplorerSetting(@"Themes\Personalize", "SystemUsesLightTheme", 0) == 1;
        var ink = widgetLight ? Hex("#111114") : Ink;
        var dim = widgetLight ? Hex("#4A4A52") : Dim;
        widgetTitle.Foreground = ink; widgetLine.Foreground = dim; widgetPlay.Foreground = ink;
        widgetTrack.Background = widgetLight ? Hex("#26000000") : Hex("#33FFFFFF");

        bool one = prefs.WidgetLines == "one";
        widgetTitle.FontSize = one ? 13 : 12; widgetLine.FontSize = 11;
        widgetLine.Visibility = one ? Visibility.Collapsed : Visibility.Visible;
        widgetCover.CornerRadius = new CornerRadius(prefs.WidgetShape == "circle" ? 15 : 8);
        widgetBody.CornerRadius = new CornerRadius(prefs.WidgetStyle == "clear" ? 8 : 12);
        widgetCover.Visibility = prefs.WidgetCover ? Visibility.Visible : Visibility.Collapsed;
        widgetWords.Visibility = prefs.WidgetText ? Visibility.Visible : Visibility.Collapsed;
        widgetPlay.Visibility = prefs.WidgetPlay ? Visibility.Visible : Visibility.Collapsed;
        PaintWidget();
        UpdateWidget();
    }

    static Brush Wash(Color c, byte alpha) { return new SolidColorBrush(Color.FromArgb(alpha, c.R, c.G, c.B)); }

    // The strip's own surface: nothing, a frosted capsule, a wash of the accent, or just an outline.
    void PaintWidget()
    {
        Brush rest = Hex("#01000000"), hot = Hex("#22808088"), edge = Brushes.Transparent; // almost clear still catches the mouse
        var c = accent.Color;
        switch (prefs.WidgetStyle)
        {
            case "frost":
                rest = Hex(widgetLight ? "#8CFFFFFF" : "#2BFFFFFF"); hot = Hex(widgetLight ? "#CCFFFFFF" : "#47FFFFFF");
                edge = Hex(widgetLight ? "#26000000" : "#2EFFFFFF");
                break;
            case "accent":
                rest = Wash(c, 0x38); hot = Wash(c, 0x5A); edge = Wash(c, 0x99);
                break;
            case "outline":
                edge = Hex(widgetLight ? "#66000000" : "#70FFFFFF");
                break;
        }
        widgetBody.Background = widgetHot ? hot : rest;
        widgetBody.BorderBrush = edge;
    }

    // A click opens or closes the island; pulling the strip sideways moves it along the taskbar.
    void WidgetDown(object sender, System.Windows.Input.MouseButtonEventArgs e)
    {
        Spot p;
        if (!GetCursorPos(out p)) return;
        intent.Stop();
        widgetPressed = true; widgetDragging = false;
        dragFromX = p.X; dragFromOffset = prefs.WidgetOffset;
        widgetBody.CaptureMouse();
    }

    void WidgetMove(object sender, System.Windows.Input.MouseEventArgs e)
    {
        Spot p;
        if (prefs.WidgetLock || !widgetPressed || e.LeftButton != System.Windows.Input.MouseButtonState.Pressed || !GetCursorPos(out p)) return;
        var source = PresentationSource.FromVisual(this);
        if (source == null) return;
        double moved = (p.X - dragFromX) * source.CompositionTarget.TransformFromDevice.M11;
        if (!widgetDragging && Math.Abs(moved) < 6) return;
        if (!widgetDragging) { widgetDragging = true; if (expanded) Expand(false); }
        prefs.WidgetOffset = dragFromOffset + (int)Math.Round(moved);
        PlaceWidget(widgetOwner);
    }

    void WidgetUp(object sender, System.Windows.Input.MouseButtonEventArgs e)
    {
        if (!widgetPressed) return;
        widgetPressed = false;
        widgetBody.ReleaseMouseCapture();
        if (widgetDragging) { widgetDragging = false; EnsureWidget(); SavePrefs(); return; }
        if (expanded) Expand(false); else OpenFor(6);
    }

    // Right-click locks the strip in place or frees it again, and says which on the strip itself.
    void WidgetLockToggle(object sender, System.Windows.Input.MouseButtonEventArgs e)
    {
        prefs.WidgetLock = !prefs.WidgetLock;
        widgetFlash = prefs.WidgetLock ? new[] { "Locked in place", "Right-click to unlock" } : new[] { "Unlocked", "Drag it, right-click to lock" };
        widgetFlashEnd = DateTime.Now.AddSeconds(2.5);
        UpdateWidget();
        SavePrefs();
        e.Handled = true;
    }

    // Docked means the island lives on the taskbar: nothing at the top, and it opens upwards.
    bool Docked { get { return prefs.InTaskbar && widget != null; } }

    // Docked at the bottom the island grows upwards; with the taskbar at the top it hangs below it.
    bool barOnTop;
    bool FromBottom { get { return Docked && !barOnTop; } }

    static bool Vertical(IntPtr taskbar)
    {
        Edges r;
        return GetWindowRect(taskbar, out r) && r.Bottom - r.Top > r.Right - r.Left;
    }

    static bool AtTop(IntPtr taskbar, System.Windows.Forms.Screen screen)
    {
        Edges r;
        return GetWindowRect(taskbar, out r) && (r.Top + r.Bottom) / 2 < screen.Bounds.Top + screen.Bounds.Height / 2;
    }

    void PlaceIsland(IntPtr taskbar)
    {
        var source = PresentationSource.FromVisual(this);
        if (source == null) return;
        var toUnits = source.CompositionTarget.TransformFromDevice;
        var toPixels = source.CompositionTarget.TransformToDevice;
        if (prefs.Monitor == "mouse" && expanded) return; // never jump away while in use
        var screen = TargetScreen();
        var all = screen.Bounds;
        double left = all.Left * toUnits.M11 + (all.Width * toUnits.M11 - Width) / 2 + prefs.PillShift, top = all.Top * toUnits.M22;
        var edge = screen.WorkingArea;
        left = Math.Max(edge.Left * toUnits.M11 - 30, Math.Min(edge.Right * toUnits.M11 - Width + 30, left)); // the window has 30 units of empty margin each side
        Edges bar;
        bool docked = Docked && GetWindowRect(taskbar, out bar);
        if (docked)
        {
            var area = screen.WorkingArea;
            left = Math.Max(area.Left * toUnits.M11, Math.Min(area.Right * toUnits.M11 - Width, widget.Left + widget.Width / 2 - Width / 2));
            GetWindowRect(taskbar, out bar);
            top = barOnTop ? bar.Bottom * toUnits.M22 : bar.Top * toUnits.M22 - Height;
        }
        bool fromBottom = docked && !barOnTop;
        var margin = fromBottom ? new Thickness(0, 0, 0, 8) : new Thickness(0, docked ? 8 : prefs.TopGap, 0, 0);
        bool moved = Math.Abs(Left - left) > 0.5 || Math.Abs(Top - top) > 0.5 || shell.Margin != margin
            || shell.VerticalAlignment != (fromBottom ? VerticalAlignment.Bottom : VerticalAlignment.Top);
        if (!moved) return;
        Left = left; Top = top;
        shell.VerticalAlignment = fromBottom ? VerticalAlignment.Bottom : VerticalAlignment.Top;
        shell.Margin = margin;
        glass.TopPill = !fromBottom;
        glass.Move((int)(left * toPixels.M11), (int)(top * toPixels.M22));
        Paint();
    }

    bool OverWidget(int x, int y)
    {
        Edges r;
        return Docked && GetWindowRect(new WindowInteropHelper(widget).Handle, out r) && x >= r.Left && x <= r.Right && (barOnTop ? y >= r.Top && y <= r.Bottom + 12 : y >= r.Top - 12 && y <= r.Bottom);
    }

    void UpdateWidget()
    {
        if (widgetBody.Child == null) return;
        bool idle = title.Text == "Nothing is playing";
        string first = timerEnd != null ? glance.Text : idle ? "Islet" : title.Text;
        string second = idle ? "Nothing is playing" : pillLine.Length > 0 ? pillLine : artist.Text;
        if (widgetFlash != null && DateTime.Now < widgetFlashEnd) { first = widgetFlash[0]; second = widgetFlash[1]; }
        string key = prefs.WidgetLines + "|" + first + "|" + second;
        if (key != widgetShown)
        {
            widgetShown = key;
            if (prefs.WidgetLines == "one")
            {
                widgetTitle.Inlines.Clear();
                widgetTitle.Inlines.Add(new System.Windows.Documents.Run(first));
                widgetTitle.Inlines.Add(new System.Windows.Documents.Run("  ·  " + second) { FontWeight = FontWeights.Normal, Foreground = widgetLine.Foreground });
            }
            else { widgetTitle.Text = first; widgetLine.Text = second; }
        }
        widgetCover.Background = cover.Background;
        ((Icon)widgetPlay.Content).Kind = playing ? "pause" : "play";

        double total = trackLength.TotalSeconds;
        bool showLine = prefs.WidgetProgress && !idle && total > 0;
        widgetTrack.Visibility = showLine ? Visibility.Visible : Visibility.Collapsed;
        widgetRow.Margin = new Thickness(6, 0, 4, showLine ? 5 : 0); // lifts the content clear of the line
        if (showLine)
        {
            double at = trackAt.TotalSeconds + (playing ? (DateTime.Now - trackStamp).TotalSeconds : 0);
            widgetScale.BeginAnimation(ScaleTransform.ScaleXProperty, new System.Windows.Media.Animation.DoubleAnimation(Math.Max(0, Math.Min(1, at / total)), TimeSpan.FromMilliseconds(500)));
        }
        PaintWidget(); // the accent may have moved with the cover
    }
}
