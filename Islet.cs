using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Effects;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using System.Windows.Automation;
using Windows.Storage.Streams;
using System.Windows.Threading;
using Windows.Media.Control;

partial class Islet : Window
{
    [DllImport("user32.dll")] static extern void keybd_event(byte vk, byte scan, uint flags, UIntPtr extra);
    [DllImport("user32.dll")] static extern bool RegisterHotKey(IntPtr h, int id, uint mods, uint vk);
    [DllImport("user32.dll")] static extern bool UnregisterHotKey(IntPtr h, int id);
    [DllImport("user32.dll")] static extern bool SetForegroundWindow(IntPtr h);
    [DllImport("user32.dll")] static extern bool GetCursorPos(out Spot p);
    [DllImport("user32.dll")] static extern bool SetWindowDisplayAffinity(IntPtr h, uint affinity);
    [DllImport("user32.dll")] static extern bool AddClipboardFormatListener(IntPtr h);
    struct Spot { public int X, Y; }
    [DllImport("user32.dll")] static extern int GetWindowLong(IntPtr h, int i);
    [DllImport("user32.dll")] static extern int SetWindowLong(IntPtr h, int i, int v);

    static readonly Brush Ink = Hex("#F7F7F5"), Dim = Hex("#D6D6DE"), Surface = Hex("#0B0B0D"),
        Card = Hex("#16FFFFFF"), Raised = Hex("#24FFFFFF"), Hover = Hex("#55FFFFFF");
    const double Wide = 540, Small = 260, Bar = 40, Lane = 200;

    // One colour, taken from the current cover, drives the progress bar, play button, equalizer and timer.
    readonly SolidColorBrush accent = new SolidColorBrush(Color.FromRgb(0xFF, 0xB5, 0x47));

    readonly Border shell = new Border(), cover = new Border(), miniCover = new Border();
    readonly TextBlock glance = Text("Islet", 13, Ink), clock = Text("", 13, Dim);
    readonly TextBlock title = Text("Nothing is playing", 17, Ink), artist = Text("Start music or a video in any app.", 12.5, Dim);
    readonly TextBlock elapsed = Text("0:00", 11, Dim), length = Text("0:00", 11, Dim);
    readonly TextBlock timerText = Text("00:00", 34, Dim), timerNote = Text("Pick a length", 12, Dim), battery = Text("", 12, Dim);
    readonly ScrollViewer body = new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled };
    readonly Grid track = new Grid();
    readonly Border fill = new Border();
    readonly Image glassLayer = new Image { Stretch = Stretch.Fill };
    double Zoom = 1;
    double FitZoom(System.Windows.Forms.Screen screen)
    {
        double dpi = PresentationSource.FromVisual(this).CompositionTarget.TransformToDevice.M11;
        return Math.Max(0.5, Math.Min(prefs.Scale / 100.0, screen.WorkingArea.Width / (556 * dpi)));
    }
    Glass glass = new Glass((int)Wide + 60, 680);
    readonly ScaleTransform bodyScale = new ScaleTransform(1, 1);
    double wide = Small, tall = Bar, wideSpeed, tallSpeed, wideGoal = Small, tallGoal = Bar, openTall = 360;
    bool moving;
    TimeSpan lastStep;
    Grid root;
    // Banner: the short pop-up for a new song (1) or a volume change (2).
    const int None = 0, Song = 1, Volume = 2, Keys = 3;
    readonly TextBlock hudKey = Text("", 13, Ink);
    Grid hudLane;
    int banner, pulses, beats;
    string announced;
    float lastLevel = -1; bool lastMuted;
    readonly Audio audio = new Audio();
    readonly Spectrum spectrum = new Spectrum();
    readonly Grid top = new Grid();
    readonly DockPanel song = new DockPanel(), hud = new DockPanel();
    readonly Border bannerCover = new Border(), hudFill = new Border(), seek = new Border();
    readonly TextBlock bannerTitle = Text("", 15, Ink), bannerArtist = Text("", 12, Dim);
    readonly Icon hudIcon = new Icon("loud", 18);
    readonly TextBlock hudValue = Text("", 12.5, Ink);
    readonly StackPanel mainPage = new StackPanel(), settingsPage = new StackPanel(), batteryBox = new StackPanel();
    readonly Border batteryFill = new Border();
    readonly DispatcherTimer bannerTimer = new DispatcherTimer();
    readonly DispatcherTimer pulse = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(50) };
    GlobalSystemMediaTransportControlsSession current;
    TimeSpan trackStart, trackLength, trackAt;
    readonly StackPanel clips = new StackPanel(), bars = new StackPanel();
    readonly List<string> history = new List<string>();
    Button playButton;
    GlobalSystemMediaTransportControlsSessionManager media;
    DateTime? timerEnd;
    bool expanded, reading, playing;
    string coverKey;
    int coverSum, coverBeat;
    DateTime coverUntil;
    readonly Dictionary<string, ImageSource> appIcons = new Dictionary<string, ImageSource>();
    // The island always closes on its own. holdUntil only delays that when it opened without the pointer.
    DateTime holdUntil, lastOver;
    readonly DispatcherTimer watch = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(100) };
    readonly DispatcherTimer intent = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(90) };

    [STAThread]
    static void Main(string[] args)
    {
        if (Updater.Finish(args)) return;
        bool first;
        using (new System.Threading.Mutex(true, "Islet.SingleInstance", out first))
        {
            if (!first) return;
            // Keeps the garbage collector from pausing in the middle of an animation.
            System.Runtime.GCSettings.LatencyMode = System.Runtime.GCLatencyMode.SustainedLowLatency;
            Vault.Save("azalea", null);
            var w = new Islet();
            if (args.Length > 0 && args[0] == "--open") w.Loaded += delegate { w.OpenFor(3); };
            new Application().Run(w);
        }
    }

    Islet()
    {
        Title = "Islet";
        LoadPrefs();
        Foreground = Ink;
        glass.Off = !prefs.Glass; glass.Clear = prefs.Clear;
        WindowStyle = WindowStyle.None; AllowsTransparency = true; Background = Brushes.Transparent;
        Topmost = true; ShowInTaskbar = false; ShowActivated = false; ResizeMode = ResizeMode.NoResize;
        Width = Wide + 60; Height = 680; Top = 0; Left = (SystemParameters.PrimaryScreenWidth - Width) / 2;
        FontFamily = new FontFamily("Segoe UI Variable Display, Segoe UI");
        UseLayoutRounding = true;
        TextOptions.SetTextFormattingMode(this, TextFormattingMode.Display);

        shell.Background = Brushes.Transparent;
        shell.CornerRadius = new CornerRadius(20);
        wide = wideGoal = prefs.PillWidth;
        shell.Width = wide; shell.Height = Bar;
        shell.Margin = new Thickness(0, 8, 0, 0);
        shell.VerticalAlignment = VerticalAlignment.Top;
        shell.HorizontalAlignment = HorizontalAlignment.Center;

        var row = new DockPanel { Height = Bar - 2, Margin = new Thickness(8, 0, 14, 0) };
        top.Children.Add(row);
        miniCover.Width = miniCover.Height = 24; miniCover.CornerRadius = new CornerRadius(12);
        miniCover.Background = Raised; miniCover.Margin = new Thickness(0, 0, 10, 0);
        row.Children.Add(miniCover);
        bars.Orientation = Orientation.Horizontal; bars.Height = 14; bars.Margin = new Thickness(10, 0, 0, 0);
        MakeBars(bars, false);
        DockPanel.SetDock(bars, Dock.Right); DockPanel.SetDock(clock, Dock.Right);
        row.Children.Add(bars); row.Children.Add(clock);
        glance.TextTrimming = TextTrimming.CharacterEllipsis;
        row.Children.Add(glance);

        BuildBody();
        var all = new StackPanel();
        // A Canvas lets the fixed-width body stay centred while the island grows around it.
        var stage = new Canvas();
        stage.Children.Add(body);
        all.Children.Add(top); all.Children.Add(stage);
        // Clip to the rounded shape so content never pokes out while the island resizes.
        all.SizeChanged += delegate { ClipShape(); };
        shell.SizeChanged += delegate
        {
            ClipShape();
            Canvas.SetLeft(body, (shell.ActualWidth - body.Width) / 2);
        };
        BuildBanners();
        var layers = new Grid();
        layers.Children.Add(all); layers.Children.Add(song); layers.Children.Add(hud);
        shell.Child = layers;
        root = new Grid { Width = Wide + 60, Height = 680, HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top };
        root.Children.Add(glassLayer);
        root.Children.Add(shell);
        Content = root;
        WatchPointer();

        shell.MouseEnter += delegate { StartIntent(); };
        shell.MouseLeave += delegate { intent.Stop(); };
        shell.MouseLeftButtonUp += delegate { if (!expanded) { intent.Stop(); OpenFor(3); } };
        intent.Tick += delegate { intent.Stop(); Expand(true); };
        watch.Tick += delegate
        {
            var now = DateTime.Now;
            if (dialogOpen || body.IsMouseCaptureWithin || PointerOver()) { lastOver = now; holdUntil = now; }
            else if (now > holdUntil && now - lastOver > TimeSpan.FromMilliseconds(prefs.CloseDelay)) Expand(false);
        };
        KeyDown += (s, e) =>
        {
            if (e.Key == Key.Escape) Expand(false);
            else holdUntil = DateTime.Now.AddSeconds(6);
        };
        Deactivated += delegate { holdUntil = DateTime.Now; };

        var tick = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(500) };
        tick.Tick += delegate { Refresh(); };
        tick.Start();
        Loaded += delegate { StartGlass(); TrackBarPosition(); StartUpdates(); Paint(); ReadClipboard(); Refresh(); EnsureWidget(); WatchFullscreen(); };
        bannerTimer.Tick += delegate { HideBanner(); };
        pulse.Tick += delegate { Pulse(); };
        pulse.Start();
    }

    // Asks Windows where the cursor is, because a resizing transparent window can miss MouseLeave.
    bool PointerOver()
    {
        Spot p;
        if (!GetCursorPos(out p)) return false;
        if (OverWidget(p.X, p.Y)) return true;
        var at = shell.PointFromScreen(new Point(p.X, p.Y));
        return root.Visibility == Visibility.Visible && at.X >= 0 && at.Y >= -8 && at.X <= shell.ActualWidth && at.Y <= shell.ActualHeight + 10;
    }

    // Hover opens after a short wait that is set in Settings; in click mode only a click opens.
    void StartIntent()
    {
        if (prefs.OpenBy != "hover") return;
        intent.Interval = TimeSpan.FromMilliseconds(Math.Max(1, prefs.HoverDelay));
        intent.Start();
    }

    void OpenFor(int seconds)
    {
        holdUntil = DateTime.Now.AddSeconds(seconds);
        Expand(true);
    }

    void ClipShape()
    {
        var content = (FrameworkElement)shell.Child;
        var corner = shell.CornerRadius.TopLeft;
        content.Clip = new RectangleGeometry(new Rect(0, 0, shell.ActualWidth, shell.ActualHeight), corner, corner);
    }

    void BuildBody()
    {
        body.Width = Wide;
        body.RenderTransform = bodyScale; body.RenderTransformOrigin = new Point(0.5, 0);
        body.Visibility = Visibility.Collapsed; body.Opacity = 0;
        var stack = mainPage;
        stack.Margin = new Thickness(16, 8, 16, 12);
        var pages = new Grid(); body.Content = pages;
        pages.Children.Add(stack);
        BuildSettings();
        pages.Children.Add(settingsPage);

        var hero = new DockPanel();
        cover.Width = cover.Height = 120; cover.CornerRadius = new CornerRadius(18);
        cover.Background = Raised; cover.Child = new Icon("music", 44);
        cover.Margin = new Thickness(0, 0, 16, 0);
        hero.Children.Add(cover);
        var info = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        title.FontWeight = FontWeights.SemiBold;
        title.TextTrimming = artist.TextTrimming = TextTrimming.CharacterEllipsis;
        info.Children.Add(title); info.Children.Add(artist);

        track.Height = 6;
        seek.Child = track; seek.Background = Brushes.Transparent; seek.BorderBrush = Brushes.Transparent;
        seek.BorderThickness = new Thickness(1); seek.CornerRadius = new CornerRadius(8);
        seek.Padding = new Thickness(0, 5, 0, 5); seek.Margin = new Thickness(-1, 6, -1, 0);
        seek.FocusVisualStyle = null;
        AutomationProperties.SetName(seek, "Seek in track, left and right arrows");
        seek.MouseLeftButtonDown += (o, e) => SeekTo(e.GetPosition(track).X / Math.Max(1, track.ActualWidth) * trackLength.TotalSeconds);
        seek.KeyDown += (o, e) =>
        {
            if (e.Key != Key.Left && e.Key != Key.Right) return;
            SeekTo(trackAt.TotalSeconds + (e.Key == Key.Right ? 5 : -5));
            e.Handled = true;
        };
        seek.GotKeyboardFocus += delegate { seek.BorderBrush = Ink; };
        seek.LostKeyboardFocus += delegate { seek.BorderBrush = Brushes.Transparent; };
        track.Children.Add(new Border { Background = Raised, CornerRadius = new CornerRadius(3) });
        fill.Background = accent; fill.CornerRadius = new CornerRadius(3);
        fill.HorizontalAlignment = HorizontalAlignment.Left; fill.Width = 0;
        track.Children.Add(fill);
        info.Children.Add(seek);
        var times = new DockPanel();
        DockPanel.SetDock(length, Dock.Right);
        times.Children.Add(length); times.Children.Add(elapsed);
        elapsed.HorizontalAlignment = HorizontalAlignment.Left;
        info.Children.Add(times);

        playButton = IconButton("play", "Play or pause", 46, 22, () => MediaKey(0xB3));
        playButton.Background = accent; playButton.Foreground = Surface;
        var transport = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center };
        transport.Children.Add(IconButton("previous", "Previous track", 38, 24, () => MediaKey(0xB1)));
        transport.Children.Add(playButton);
        transport.Children.Add(IconButton("next", "Next track", 38, 24, () => MediaKey(0xB0)));
        info.Children.Add(transport);
        hero.Children.Add(info);
        stack.Children.Add(hero);
        BuildLyrics(stack);
        BuildTarnRow(stack);
        BuildStats(stack);

        var cards = new Grid { Margin = new Thickness(0, 14, 0, 0) };
        cards.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(200) });
        cards.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(8) });
        cards.ColumnDefinitions.Add(new ColumnDefinition());

        var timer = new StackPanel();
        timerText.FontWeight = FontWeights.Light; timerText.HorizontalAlignment = HorizontalAlignment.Center;
        timerNote.HorizontalAlignment = HorizontalAlignment.Center;
        timer.Children.Add(timerText); timer.Children.Add(timerNote);
        var presets = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 10, 0, 0) };
        foreach (var m in new[] { 5, 15, 25 })
        {
            var minutes = m;
            var chip = Btn(minutes + "m", () => StartTimer(minutes));
            Label(chip, minutes + " minute timer"); chip.Width = 40; chip.Margin = new Thickness(2, 0, 2, 0);
            presets.Children.Add(chip);
        }
        presets.Children.Add(IconButton("stop", "Stop timer", 32, 16, () => { timerEnd = null; Refresh(); }));
        timer.Children.Add(presets);
        var timerCard = CardOf(timer);
        timerCard.MouseWheel += (s, e) => { Wheel(e.Delta); e.Handled = true; };
        timerCard.ToolTip = "Scroll to add or remove a minute.";
        cards.Children.Add(timerCard);

        var clipCard = CardOf(clips);
        Grid.SetColumn(clipCard, 2);
        cards.Children.Add(clipCard);
        stack.Children.Add(cards);
        BuildShelf(stack);
        ShowClips(null);

        var foot = new DockPanel { Margin = new Thickness(0, 10, 0, 0) };
        var quit = IconButton("power", "Quit Islet", 32, 17, () => Application.Current.Shutdown());
        DockPanel.SetDock(quit, Dock.Right);
        foot.Children.Add(quit);
        var gear = IconButton("gear", "Settings", 32, 19, () => GoTo(settingsPage));
        DockPanel.SetDock(gear, Dock.Right);
        foot.Children.Add(gear);
        BuildAppButtons(foot);
        batteryBox.Orientation = Orientation.Horizontal; batteryBox.Margin = new Thickness(0, 0, 10, 0);
        battery.Margin = new Thickness(0, 0, 7, 0);
        batteryBox.Children.Add(battery);
        batteryFill.Background = Ink; batteryFill.CornerRadius = new CornerRadius(1.5);
        batteryFill.HorizontalAlignment = HorizontalAlignment.Left; batteryFill.Margin = new Thickness(1.5);
        batteryBox.Children.Add(new Border { Width = 25, Height = 13, CornerRadius = new CornerRadius(4), BorderThickness = new Thickness(1),
            BorderBrush = Dim, Child = batteryFill, VerticalAlignment = VerticalAlignment.Center });
        batteryBox.Children.Add(new Border { Width = 2, Height = 5, Background = Dim, CornerRadius = new CornerRadius(1),
            Margin = new Thickness(1, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center });
        DockPanel.SetDock(batteryBox, Dock.Right);
        foot.Children.Add(batteryBox);
        var volume = new StackPanel { Orientation = Orientation.Horizontal };
        volume.Children.Add(IconButton("quiet", "Volume down", 32, 19, () => MediaKey(0xAE)));
        volume.Children.Add(IconButton("mute", "Mute", 32, 19, () => MediaKey(0xAD)));
        volume.Children.Add(IconButton("loud", "Volume up", 32, 19, () => MediaKey(0xAF)));
        foot.Children.Add(volume);
        stack.Children.Add(foot);
    }

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        var handle = new WindowInteropHelper(this).Handle;
        SetWindowLong(handle, -20, GetWindowLong(handle, -20) | 0x80); // tool window: hidden from Alt+Tab
        AddClipboardFormatListener(handle);
        ApplyCapture();
        hotkeyHandle = handle;
        RegisterShortcut();
        BuildTray();
        HwndSource.FromHwnd(handle).AddHook((IntPtr h, int msg, IntPtr w, IntPtr l, ref bool handled) =>
        {
            if (msg == 0x031D) Dispatcher.BeginInvoke(DispatcherPriority.Background, new Action(ReadClipboard));
            if (msg == 0x0312)
            {
                if (expanded) Expand(false);
                else { OpenFor(6); SetForegroundWindow(h); Activate(); playButton.Focus(); }
                handled = true;
            }
            return IntPtr.Zero;
        });
    }

    IntPtr hotkeyHandle;

    // The shortcut comes from settings; a combination another app owns is reported on the battery label.
    bool RegisterShortcut()
    {
        UnregisterHotKey(hotkeyHandle, 1);
        bool ok = RegisterHotKey(hotkeyHandle, 1, (uint)prefs.HotkeyMods | 0x4000, (uint)prefs.HotkeyKey);
        battery.ToolTip = ok ? null : ShortcutText(prefs.HotkeyMods, prefs.HotkeyKey) + " is taken by another app.";
        return ok;
    }

    static string ShortcutText(int mods, int vk)
    {
        var parts = new List<string>();
        if ((mods & 2) != 0) parts.Add("Ctrl");
        if ((mods & 1) != 0) parts.Add("Alt");
        if ((mods & 4) != 0) parts.Add("Shift");
        if ((mods & 8) != 0) parts.Add("Win");
        var key = KeyInterop.KeyFromVirtualKey(vk).ToString();
        if (key.Length == 2 && key[0] == 'D' && char.IsDigit(key[1])) key = key.Substring(1);
        parts.Add(key);
        return string.Join("+", parts.ToArray());
    }

    double OpenHeight()
    {
        var work = TargetScreen().WorkingArea;
        double dpi = PresentationSource.FromVisual(this).CompositionTarget.TransformToDevice.M22;
        body.MaxHeight = Math.Max(110.0, Math.Min(680, work.Height / (dpi * Zoom)) - Bar - (Docked ? 16 : prefs.TopGap + 8));
        body.UpdateLayout();
        body.Measure(new Size(Wide, double.PositiveInfinity));
        return Bar + body.DesiredSize.Height;
    }

    void Expand(bool open)
    {
        if (open == expanded) return;
        expanded = open;
        if (open) { ClearBanner(); FadeIn(top); glass.Open = true; root.Visibility = Visibility.Visible; HideForFullscreen(); }
        if (timerEnd == null) glance.Text = Headline();
        if (open) { body.Visibility = Visibility.Visible; watch.Start(); ShowPage(mainPage); openTall = OpenHeight(); PollTarn(); }
        else { closedAt = DateTime.UtcNow; watch.Stop(); Keyboard.ClearFocus(); }
        UpdateClock();
        MoveTo(open ? Wide : PillWidth(), open ? openTall : Bar);
    }

    // The clock gives way to the equalizer while music plays and the island is closed.
    void UpdateClock()
    {
        clock.Visibility = prefs.ShowClock && !(bars.Visibility == Visibility.Visible && !expanded) ? Visibility.Visible : Visibility.Collapsed;
    }

    void MoveTo(double w, double h)
    {
        wideGoal = w; tallGoal = h;
        if (moving) return;
        moving = true; lastStep = TimeSpan.Zero;
        body.CacheMode = new BitmapCache { RenderAtScale = Zoom };
        CompositionTarget.Rendering += Step;
    }

    // A damped spring: opening overshoots slightly, closing settles without bouncing.
    void Step(object sender, EventArgs e)
    {
        var time = ((RenderingEventArgs)e).RenderingTime;
        if (time == lastStep) return;
        double dt = lastStep == TimeSpan.Zero ? 1.0 / 60 : Math.Min((time - lastStep).TotalSeconds, 1.0 / 20);
        lastStep = time;
        bool growing = expanded || banner != None;
        double stiffness = growing ? 300 : 340, damping = growing ? 25 : 35;
        if (prefs.Motion == "calm") { stiffness = growing ? 220 : 260; damping = growing ? 30 : 34; }
        else if (prefs.Motion == "bouncy") { stiffness = growing ? 380 : 380; damping = growing ? 17 : 26; }
        for (int i = 0; i < 4; i++)
        {
            wideSpeed += (stiffness * (wideGoal - wide) - damping * wideSpeed) * dt / 4;
            tallSpeed += (stiffness * (tallGoal - tall) - damping * tallSpeed) * dt / 4;
            wide += wideSpeed * dt / 4;
            tall += tallSpeed * dt / 4;
        }
        bool settled = Math.Abs(wide - wideGoal) + Math.Abs(tall - tallGoal) < 0.5 && Math.Abs(wideSpeed) + Math.Abs(tallSpeed) < 8;
        if (settled)
        {
            wide = wideGoal; tall = tallGoal; wideSpeed = tallSpeed = 0;
            moving = false;
            body.CacheMode = null;
            CompositionTarget.Rendering -= Step;
            if (!expanded) { body.Visibility = Visibility.Collapsed; glass.Open = banner != None; }
        }
        Paint();
    }

    void Paint()
    {
        double w = Math.Max(Math.Min(Small, prefs.PillWidth) - 20, wide), h = Math.Max(Bar - 4, tall);
        double open = Math.Max(0, Math.Min(1, (h - Bar) / Math.Max(1, openTall - Bar)));
        double corner = Math.Min(h / 2, banner == Song ? 30 : 20 + (prefs.Glass ? 14 : 20) * Math.Min(1, open * 3));
        shell.CornerRadius = new CornerRadius(corner);
        shell.Width = w; shell.Height = h;
        body.Opacity = banner == None ? open * open : 0;
        bodyScale.ScaleX = bodyScale.ScaleY = 0.9 + 0.1 * open;
        if (Docked)
        {
            // No pill of its own here: it fades into the taskbar strip as it closes.
            bool idle = !expanded && banner == None && !moving;
            root.Visibility = idle || (barHidden && !expanded) ? Visibility.Hidden : Visibility.Visible;
            root.Opacity = banner != None ? 1 : Math.Max(0, Math.Min(1, (h - Bar) / 90));
        }
        else { root.Visibility = Visibility.Visible; root.Opacity = 1; }
        double x = SideDock ? (barLeft ? 8 : 592 - w) : (600 - w) / 2;
        double y = SideDock ? (680 - h) / 2 : FromBottom ? 672 - h : Docked ? 8 : prefs.TopGap;
        glass.Draw(x, y, w, h, corner);
    }

    void StartGlass()
    {
        var dpi = PresentationSource.FromVisual(this).CompositionTarget.TransformToDevice.M11;
        Zoom = FitZoom(TargetScreen());
        double factor = Zoom * dpi;
        Width = 600 * Zoom; Height = 680 * Zoom;
        root.LayoutTransform = new ScaleTransform(Zoom, Zoom);
        var previous = glass;
        previous.Stopped = true;
        int w = (int)Math.Round(600 * factor), h = (int)Math.Round(680 * factor);
        glass = new Glass(w, h, factor) { Open = expanded || banner != None, Off = !prefs.Glass,
            Clear = prefs.Clear, Tint = accent.Color, Tinted = glass.Tinted, Captured = glass.Captured, Paused = away };
        glass.TopPill = !Docked;
        if (glass.Open && glass.Captured) glass.KeepBackground(previous);
        glassLayer.Source = glass.Surface;
        glass.Watch(new System.Drawing.Rectangle((int)Math.Round(Left * dpi), (int)Math.Round(Top * dpi), w, h),
            Dispatcher, () => { if (!moving) Paint(); });
    }

    static void Animate(UIElement target, DependencyProperty property, double to, int ms, IEasingFunction ease, Action done)
    {
        var a = new DoubleAnimation(to, TimeSpan.FromMilliseconds(ms)) { EasingFunction = ease };
        if (done != null) a.Completed += delegate { done(); };
        target.BeginAnimation(property, a);
    }

    readonly Random random = new Random();

    async void Refresh()
    {
        clock.Text = DateTime.Now.ToString("HH:mm");
        var power = System.Windows.Forms.SystemInformation.PowerStatus;
        // A desktop reports NoSystemBattery with the level at 100%, so the level alone is not enough.
        var charge = power.BatteryChargeStatus;
        bool noBattery = (charge & System.Windows.Forms.BatteryChargeStatus.NoSystemBattery) != 0
            || charge == System.Windows.Forms.BatteryChargeStatus.Unknown || power.BatteryLifePercent > 1;
        batteryBox.Visibility = noBattery ? Visibility.Collapsed : Visibility.Visible;
        battery.Text = Math.Round(power.BatteryLifePercent * 100) + "%";
        batteryFill.Width = 20 * Math.Min(1, power.BatteryLifePercent);
        await ReadMedia();

        string left = null;
        if (timerEnd != null)
        {
            var t = timerEnd.Value - DateTime.Now;
            if (t.TotalSeconds <= 0)
            {
                timerEnd = null;
                System.Media.SystemSounds.Exclamation.Play();
                timerText.Text = "00:00"; timerText.Foreground = accent; timerNote.Text = "Time is up";
                OpenFor(6);
            }
            else
            {
                var whole = TimeSpan.FromSeconds(Math.Ceiling(t.TotalSeconds));
                left = string.Format("{0:00}:{1:00}", (int)whole.TotalMinutes, whole.Seconds);
                timerText.Text = left; timerText.Foreground = accent; timerNote.Text = "remaining";
            }
        }
        else if (timerNote.Text == "remaining") { timerText.Text = "00:00"; timerText.Foreground = Dim; timerNote.Text = "Pick a length"; }

        glance.Text = left != null ? "Timer " + left : Headline();
        glance.Foreground = left != null ? accent : Ink;
        if (++beats % 4 == 0) EnsureWidget();
        UpdateWidget();
        UpdateTray();
        HideForFullscreen();
        ReadStats();
        UpdateWaveVisibility();
        UpdateClock();
    }

    void BuildBanners()
    {
        song.Width = 400; song.Height = 76; song.VerticalAlignment = VerticalAlignment.Top;
        bannerCover.Width = bannerCover.Height = 54; bannerCover.CornerRadius = new CornerRadius(14);
        bannerCover.Background = Raised; bannerCover.Margin = new Thickness(12, 0, 14, 0);
        song.Children.Add(bannerCover);
        var names = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 18, 0) };
        bannerTitle.FontWeight = FontWeights.SemiBold;
        bannerTitle.TextTrimming = bannerArtist.TextTrimming = TextTrimming.CharacterEllipsis;
        names.Children.Add(bannerTitle); names.Children.Add(bannerArtist);
        song.Children.Add(names);

        hud.Width = 320; hud.Height = Bar; hud.VerticalAlignment = VerticalAlignment.Top;
        hudIcon.Margin = new Thickness(16, 0, 12, 0);
        hud.Children.Add(hudIcon);
        hudValue.Width = 44; hudValue.TextAlignment = TextAlignment.Right; hudValue.Margin = new Thickness(10, 0, 16, 0);
        DockPanel.SetDock(hudValue, Dock.Right);
        hud.Children.Add(hudValue);
        var level = hudLane = new Grid { Width = Lane, Height = 6, VerticalAlignment = VerticalAlignment.Center };
        hudKey.Visibility = Visibility.Collapsed;
        DockPanel.SetDock(hudKey, Dock.Left);
        hud.Children.Add(hudKey);
        level.Children.Add(new Border { Background = Raised, CornerRadius = new CornerRadius(3) });
        hudFill.Background = accent; hudFill.CornerRadius = new CornerRadius(3);
        hudFill.HorizontalAlignment = HorizontalAlignment.Left;
        level.Children.Add(hudFill);
        hudFill.Width = 0; // an animation cannot start from the default width, which is not a number
        hud.Children.Add(level);

        foreach (var panel in new[] { song, hud }) { panel.Visibility = Visibility.Collapsed; panel.IsHitTestVisible = false; }
    }

    void ShowBanner(int kind)
    {
        if (expanded || silenced || gameOver || (kind == Song && !prefs.SongPopup) || (kind == Volume && !prefs.VolumePopup) || (kind == Keys && !prefs.KeyPopup)) return;
        banner = kind;
        glass.Open = true;
        root.Visibility = Visibility.Visible;
        top.Visibility = Visibility.Hidden;
        song.Visibility = kind == Song ? Visibility.Visible : Visibility.Collapsed;
        hud.Visibility = kind == Song ? Visibility.Collapsed : Visibility.Visible;
        hudIcon.Visibility = hudValue.Visibility = hudLane.Visibility = kind == Volume ? Visibility.Visible : Visibility.Collapsed;
        hudKey.Visibility = kind == Keys ? Visibility.Visible : Visibility.Collapsed;
        hudKey.Margin = new Thickness(20, 0, 20, 0);
        FadeIn(kind == Song ? (UIElement)song : hud);
        if (kind == Song) { bannerTitle.Text = title.Text; bannerArtist.Text = artist.Text; }
        bannerTimer.Stop();
        bannerTimer.Interval = TimeSpan.FromSeconds(kind == Song ? 3 : 1.4);
        hudKey.HorizontalAlignment = HorizontalAlignment.Center;
        bannerTimer.Start();
        MoveTo(kind == Song ? song.Width : hud.Width, kind == Song ? song.Height : Bar);
    }

    void ClearBanner()
    {
        banner = None;
        bannerTimer.Stop();
        song.Visibility = hud.Visibility = Visibility.Collapsed;
        top.Visibility = Visibility.Visible;
    }

    void HideBanner()
    {
        ClearBanner();
        FadeIn(top);
        MoveTo(PillWidth(), Bar);
    }

    // Twenty times a second: move the equalizer with the sound, and notice volume changes.
    void Pulse()
    {
        FollowLyrics();
        if (expanded && pulses % 40 == 1) PollTarn();
        UpdateWave();
        // Repaint while the cover colour is still fading into the glass.
        if (glass.Tint != accent.Color) { glass.Tint = accent.Color; if (!moving) Paint(); }

        if (++pulses % 3 != 0) return;
        WatchLockKeys();
        FollowMouse();
        float level; bool muted;
        if (!audio.TryVolume(out level, out muted)) { lastLevel = -1; return; }
        bool changed = lastLevel >= 0 && (Math.Abs(level - lastLevel) > 0.004 || muted != lastMuted);
        lastLevel = level; lastMuted = muted;
        if (!changed) return;
        hudIcon.Kind = muted ? "mute" : level < 0.5f ? "quiet" : "loud";
        hudValue.Text = muted ? "Muted" : Math.Round(level * 100) + "%";
        Animate(hudFill, FrameworkElement.WidthProperty, muted ? 0 : Lane * level, 120, null, null);
        ShowBanner(Volume);
    }

    void SeekTo(double seconds)
    {
        if (current == null || trackLength <= TimeSpan.Zero) return;
        seconds = Math.Max(0, Math.Min(trackLength.TotalSeconds, seconds));
        var ignored = current.TryChangePlaybackPositionAsync((trackStart + TimeSpan.FromSeconds(seconds)).Ticks);
    }

    async Task ReadMedia()
    {
        if (reading) return;
        reading = true;
        try
        {
            if (media == null) media = await Wait(GlobalSystemMediaTransportControlsSessionManager.RequestAsync());
            var session = media.GetCurrentSession();
            current = session;
            playerId = session == null ? "" : session.SourceAppUserModelId;
            if (session == null) { if (!Between()) Idle("Start music or a video in any app."); return; }
            var info = await Wait(session.TryGetMediaPropertiesAsync());
            if (string.IsNullOrEmpty(info.Title)) { if (Between()) return; }
            else quietSince = null;
            var before = title.Text;
            title.Text = string.IsNullOrEmpty(info.Title) ? "Untitled track" : info.Title;
            if (title.Text != before) { FadeIn(title); FadeIn(artist); }
            artist.Text = string.IsNullOrEmpty(info.Artist) ? "Unknown artist" : info.Artist;
            album = info.AlbumTitle ?? "";
            playing = session.GetPlaybackInfo().PlaybackStatus == GlobalSystemMediaTransportControlsSessionPlaybackStatus.Playing;
            ((Icon)playButton.Content).Kind = playing ? "pause" : "play";
            if (announced != null && announced != title.Text && playing) ShowBanner(Song);
            if (announced == null || playing) announced = title.Text;
            bool canSeek = session.GetPlaybackInfo().Controls.IsPlaybackPositionEnabled;
            seek.Focusable = canSeek; seek.IsHitTestVisible = canSeek;
            seek.Cursor = canSeek ? Cursors.Hand : null;

            var line = session.GetTimelineProperties();
            var total = line.EndTime - line.StartTime;
            var at = line.Position - line.StartTime;
            if (playing && total > TimeSpan.Zero) at += DateTimeOffset.Now - line.LastUpdatedTime;
            if (at > total) at = total;
            if (at < TimeSpan.Zero) at = TimeSpan.Zero;
            trackStart = line.StartTime; trackLength = total; trackAt = at; trackStamp = DateTime.Now;
            WantLyrics();
            Animate(fill, FrameworkElement.WidthProperty, total > TimeSpan.Zero ? track.ActualWidth * at.TotalSeconds / total.TotalSeconds : 0, 500, null, null);
            elapsed.Text = total > TimeSpan.Zero ? Stamp(at) : "";
            length.Text = total > TimeSpan.Zero ? Stamp(total) : "Live";

            // Players often publish the title first and keep the last cover for a moment. After a change, keep
            // reading the picture for a while and swap it the moment its bytes differ, then check now and then.
            var key = title.Text + "|" + artist.Text;
            bool fresh = key != coverKey;
            if (fresh) { coverKey = key; coverUntil = DateTime.Now.AddSeconds(20); }
            // The last cover stays up for two seconds, long enough for most players to send the next one.
            if (info.Thumbnail == null) { if (coverSum == 0 ? fresh : DateTime.Now > coverUntil.AddSeconds(-18)) ClearCover(); }
            else if (fresh || coverSum == 0 || DateTime.Now < coverUntil || ++coverBeat % 20 == 0) await ReadCover(info.Thumbnail);
        }
        catch (Exception)
        {
            media = null;
            if (!Between()) Idle("Windows did not return media details. Retrying.");
        }
        finally { reading = false; }
    }

    DateTime? quietSince;

    // Players vanish for a moment between songs. Keep the last one on show for three seconds before calling it idle.
    bool Between()
    {
        if (title.Text == "Nothing is playing") return false;
        if (quietSince == null) quietSince = DateTime.UtcNow;
        return DateTime.UtcNow - quietSince.Value < TimeSpan.FromSeconds(3);
    }

    static void FadeIn(UIElement target)
    {
        target.BeginAnimation(UIElement.OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(350)) { EasingFunction = new CubicEase() });
    }

    static string Stamp(TimeSpan t) { return t.ToString(t.TotalHours >= 1 ? @"h\:mm\:ss" : @"m\:ss"); }

    void Idle(string note)
    {
        title.Text = "Nothing is playing"; artist.Text = note;
        album = "";
        announced = announced ?? ""; current = null; trackLength = TimeSpan.Zero; seek.Focusable = false;
        coverKey = null;
        WantLyrics();
        playing = false; fill.BeginAnimation(FrameworkElement.WidthProperty, null); fill.Width = 0; elapsed.Text = length.Text = "";
        ((Icon)playButton.Content).Kind = "play";
        ClearCover();
    }

    // No picture from the player: show the player's own icon, or a note.
    void ClearCover()
    {
        coverSum = 0;
        wallpaperCover = null;
        cover.Background = Raised; miniCover.Background = Raised; bannerCover.Background = Raised;
        coverColor = null;
        ApplyAccent();
        var app = AppIconOf(current);
        cover.Child = app != null ? (UIElement)new Image { Source = app, Width = 56, Height = 56 } : new Icon("music", 44);
    }

    // Win32 players report their exe name as the app id; Store apps have no exe to read an icon from.
    ImageSource AppIconOf(GlobalSystemMediaTransportControlsSession session)
    {
        string id;
        try { id = session == null ? null : session.SourceAppUserModelId; }
        catch (Exception) { return null; }
        if (string.IsNullOrEmpty(id)) return null;
        ImageSource known;
        if (appIcons.TryGetValue(id, out known)) return known;
        ImageSource found = null;
        try
        {
            var name = System.IO.Path.GetFileNameWithoutExtension(id);
            foreach (var process in System.Diagnostics.Process.GetProcessesByName(name))
            {
                string file = null;
                try { file = process.MainModule.FileName; } catch (Exception) { }
                if (file == null) continue;
                using (var icon = System.Drawing.Icon.ExtractAssociatedIcon(file))
                    found = System.Windows.Interop.Imaging.CreateBitmapSourceFromHIcon(icon.Handle, Int32Rect.Empty, BitmapSizeOptions.FromEmptyOptions());
                found.Freeze();
                break;
            }
        }
        catch (Exception) { }
        appIcons[id] = found;
        return found;
    }

    async Task ReadCover(IRandomAccessStreamReference source)
    {
        byte[] bytes;
        try
        {
            var stream = await Wait(source.OpenReadAsync());
            var reader = new DataReader(stream.GetInputStreamAt(0));
            var size = (uint)stream.Size;
            await Wait<uint>(reader.LoadAsync(size));
            bytes = new byte[size];
            reader.ReadBytes(bytes);
        }
        catch (Exception) { return; } // the player is still writing it; the next read tries again

        int sum = unchecked((int)2166136261);
        foreach (var b in bytes) sum = unchecked((sum ^ b) * 16777619);
        if (sum == 0) sum = 1;
        if (sum == coverSum) return; // same picture as before

        var image = new BitmapImage();
        try
        {
            image.BeginInit();
            image.CacheOption = BitmapCacheOption.OnLoad;
            image.DecodePixelHeight = 240;
            image.StreamSource = new System.IO.MemoryStream(bytes);
            image.EndInit();
        }
        catch (Exception)
        {
            // A broken picture must not take the song down with it.
            if (coverSum != 0 && DateTime.Now > coverUntil.AddSeconds(-18)) ClearCover();
            return;
        }
        coverSum = sum;

        wallpaperCover = bytes;
        var brush = new ImageBrush(image) { Stretch = Stretch.UniformToFill };
        cover.Background = brush; miniCover.Background = brush; bannerCover.Background = brush; cover.Child = null;
        coverColor = Pick(image);
        ApplyAccent();
        FadeIn(cover); FadeIn(miniCover);
    }

    // Saturation-weighted average, then brightened so it stays readable on the near-black surface.
    static Color Pick(BitmapSource image)
    {
        var src = new FormatConvertedBitmap(image, PixelFormats.Bgra32, null, 0);
        var px = new byte[src.PixelWidth * src.PixelHeight * 4];
        src.CopyPixels(px, src.PixelWidth * 4, 0);
        double r = 0, g = 0, b = 0, sum = 0;
        for (int i = 0; i < px.Length; i += 16)
        {
            int max = Math.Max(px[i], Math.Max(px[i + 1], px[i + 2])), min = Math.Min(px[i], Math.Min(px[i + 1], px[i + 2]));
            double weight = (double)(max - min) * (max - min) + 1;
            b += px[i] * weight; g += px[i + 1] * weight; r += px[i + 2] * weight; sum += weight;
        }
        r /= sum; g /= sum; b /= sum;
        double peak = Math.Max(1, Math.Max(r, Math.Max(g, b)));
        r *= 255 / peak; g *= 255 / peak; b *= 255 / peak;
        return Color.FromRgb((byte)(r * 0.7 + 76), (byte)(g * 0.7 + 76), (byte)(b * 0.7 + 76));
    }

    // AsTask() needs the SDK's Windows.winmd, which a stock Windows install lacks.
    static Task<T> Wait<T>(Windows.Foundation.IAsyncOperation<T> operation)
    {
        var source = new TaskCompletionSource<T>();
        operation.Completed = (o, status) =>
        {
            if (status == Windows.Foundation.AsyncStatus.Completed) source.SetResult(o.GetResults());
            else source.SetException(o.ErrorCode ?? new OperationCanceledException());
        };
        return source.Task;
    }

    // Clipboard history stays in memory only and is gone when Islet quits.
    void ReadClipboard()
    {
        if (!prefs.Clipboard) return;
        try
        {
            if (!Clipboard.ContainsText()) return;
            // Password managers set this format to ask history tools to skip the item.
            if (Clipboard.ContainsData("ExcludeClipboardContentFromMonitorProcessing")) return;
            var text = Clipboard.GetText();
            if (LooksSecret(text)) return;
            if (string.IsNullOrWhiteSpace(text) || (history.Count > 0 && history[0] == text)) return;
            history.Remove(text);
            history.Insert(0, text);
            if (history.Count > 4) history.RemoveAt(4);
            ShowClips(null);
        }
        catch (COMException) { ShowClips("Another app is holding the clipboard. Retrying."); }
    }

    void ShowClips(string error)
    {
        clips.Children.Clear();
        if (error != null || history.Count == 0)
        {
            var note = Text(error ?? (prefs.Clipboard ? "Copy some text and it shows up here." : "Clipboard history is off. Turn it on in Settings."), 12, Dim);
            note.TextWrapping = TextWrapping.Wrap; note.Margin = new Thickness(6);
            clips.Children.Add(note);
        }
        foreach (var item in history.GetRange(0, Math.Min(3, history.Count)))
        {
            var copy = item;
            var row = new DockPanel();
            var icon = new Icon("copy", 14); icon.Margin = new Thickness(0, 0, 8, 0);
            icon.SetValue(System.Windows.Documents.TextElement.ForegroundProperty, Dim);
            row.Children.Add(icon);
            row.Children.Add(new TextBlock { Text = copy.Trim().Replace("\r", " ").Replace("\n", " "), TextTrimming = TextTrimming.CharacterEllipsis });
            var b = Btn(row, () =>
            {
                try { Clipboard.SetText(copy); }
                catch (COMException) { ShowClips("Copy failed because the clipboard is busy. Try again."); }
            });
            Label(b, "Copy again: " + copy);
            b.HorizontalContentAlignment = HorizontalAlignment.Stretch;
            b.Margin = new Thickness(0, 2, 0, 2);
            clips.Children.Add(b);
        }
        if (expanded) { openTall = OpenHeight(); MoveTo(Wide, openTall); }
    }

    void StartTimer(int minutes) { timerEnd = DateTime.Now.AddMinutes(minutes); Refresh(); }

    void MediaKey(byte vk)
    {
        keybd_event(vk, 0, 0, UIntPtr.Zero);
        keybd_event(vk, 0, 2, UIntPtr.Zero);
    }

    static Brush Hex(string s) { var b = (Brush)new BrushConverter().ConvertFromString(s); b.Freeze(); return b; }

    static TextBlock Text(string s, double size, Brush color)
    {
        return new TextBlock { Text = s, FontSize = size, Foreground = color, VerticalAlignment = VerticalAlignment.Center };
    }

    static Border CardOf(UIElement child)
    {
        return new Border { Background = Card, CornerRadius = new CornerRadius(20), Padding = new Thickness(8, 8, 8, 10), Child = child };
    }

    static void Label(Button b, string name) { AutomationProperties.SetName(b, name); b.ToolTip = name; }

    static Button IconButton(string code, string name, double size, double glyph, Action click)
    {
        var b = Btn(new Icon(code, glyph), click);
        b.Width = b.Height = size; b.Background = Brushes.Transparent;
        b.Tag = new CornerRadius(size / 2);
        b.Margin = new Thickness(3, 0, 3, 0);
        Label(b, name);
        return b;
    }

    static Button Btn(object content, Action click)
    {
        var parent = System.Windows.Data.RelativeSource.TemplatedParent;
        var frame = new FrameworkElementFactory(typeof(Border), "frame");
        frame.SetValue(Border.CornerRadiusProperty, new System.Windows.Data.Binding("Tag") { RelativeSource = parent, TargetNullValue = new CornerRadius(9), FallbackValue = new CornerRadius(9) });
        frame.SetValue(Border.BackgroundProperty, new TemplateBindingExtension(Control.BackgroundProperty));
        frame.SetValue(Border.BorderThicknessProperty, new Thickness(2));
        frame.SetValue(Border.BorderBrushProperty, Brushes.Transparent);
        var inner = new FrameworkElementFactory(typeof(ContentPresenter));
        inner.SetValue(FrameworkElement.VerticalAlignmentProperty, VerticalAlignment.Center);
        inner.SetValue(FrameworkElement.MarginProperty, new System.Windows.Data.Binding("Padding") { RelativeSource = parent });
        inner.SetValue(FrameworkElement.HorizontalAlignmentProperty,
            new System.Windows.Data.Binding("HorizontalContentAlignment") { RelativeSource = parent });
        frame.AppendChild(inner);

        var template = new ControlTemplate(typeof(Button)) { VisualTree = frame };
        // Opacity and outline, so hover works on both the accent button and the dark ones.
        var hover = new Trigger { Property = UIElement.IsMouseOverProperty, Value = true };
        hover.Setters.Add(new Setter(Border.BorderBrushProperty, Hover, "frame"));
        var press = new Trigger { Property = System.Windows.Controls.Primitives.ButtonBase.IsPressedProperty, Value = true };
        press.Setters.Add(new Setter(UIElement.OpacityProperty, 0.65, "frame"));
        var focus = new Trigger { Property = UIElement.IsKeyboardFocusedProperty, Value = true };
        focus.Setters.Add(new Setter(Border.BorderBrushProperty, Ink, "frame"));
        template.Triggers.Add(hover); template.Triggers.Add(press); template.Triggers.Add(focus);

        var button = new Button { Content = content, Template = template, Foreground = Ink, Background = Raised, MinHeight = 30,
            Padding = content is DockPanel ? new Thickness(8, 0, 8, 0) : new Thickness(0),
            FontSize = 12, FocusVisualStyle = null, HorizontalContentAlignment = HorizontalAlignment.Center };
        button.Click += delegate { click(); };

        var scale = new ScaleTransform(1, 1);
        button.RenderTransform = scale; button.RenderTransformOrigin = new Point(0.5, 0.5);
        double lift = content is DockPanel ? 1.02 : 1.1;
        button.MouseEnter += delegate { Pop(scale, lift); };
        button.MouseLeave += delegate { Pop(scale, 1); };
        button.PreviewMouseLeftButtonDown += delegate { Pop(scale, 0.9); };
        button.PreviewMouseLeftButtonUp += delegate { Pop(scale, lift); };
        return button;
    }

    static void Pop(ScaleTransform scale, double to)
    {
        var a = new DoubleAnimation(to, TimeSpan.FromMilliseconds(280))
            { EasingFunction = new BackEase { Amplitude = 0.6 } };
        scale.BeginAnimation(ScaleTransform.ScaleXProperty, a);
        scale.BeginAnimation(ScaleTransform.ScaleYProperty, a);
    }
}
