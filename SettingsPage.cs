using System;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Shapes;
using Microsoft.Win32;

partial class Islet
{
    // Every field is saved as name=value.
    class Prefs
    {
        public bool Glass = true, Clear = false, CoverColor = true, SongPopup = true, VolumePopup = true,
            Clipboard = true, Lyrics = true, LyricsInPill = true, Screenshots = true, InTaskbar = false, HideFullscreen = true, Stats = true, Shelf = true, KeyPopup = true;
        public string Monitor = ""; // empty for the main screen, "mouse", or a device name
        public string OpenBy = "hover"; // "hover" or "click"
        public int HoverDelay = 90, CloseDelay = 400; // milliseconds
        public string Accent = "#FFB547"; // used when the colour does not come from the cover
        public int TopGap = 8, PillShift = 0; // top of screen: distance from the edge, sideways shift
        public string WidgetAnchor = "auto"; // "auto", "left", "center" or "right"
        public int WidgetOffset = 0, WidgetWidth = 260; // taskbar strip
        public bool WidgetCover = true, WidgetText = true, WidgetPlay = true, WidgetProgress = true, WidgetLock = false;
        public string WidgetStyle = "frost", WidgetLines = "two", WidgetShape = "square"; // "clear", "frost", "accent", "outline"; "two" or "one"; "square" or "circle"
        public int PillWidth = 260;
        public int HotkeyMods = 3, HotkeyKey = 0x49; // Windows modifier bits (Alt 1, Ctrl 2, Shift 4, Win 8) and virtual key: Ctrl+Alt+I
        public bool HideIdle = false, ShowClock = true, LyricContext = true, LyricSweep = true;
        public string Motion = "smooth"; // "calm", "smooth" or "bouncy"
        public bool WaveEnabled = true, WavePill = true, WaveSmooth = true, WaveRound = true, WaveIdle = false, WaveAccent = true;
        public string WaveSource = "player", WaveOutput = "", WaveApp = "";
        public int WaveGain = 140, WaveGate = 1, WaveHeight = 16, WaveCount = 8, WaveDecay = 35;
        public int LyricSize = 18, Scale = 100, SlideMinutes = 10;
        public bool AutoUpdate = false, Nightly = false;

        // A hand-edited file can hold any number; keep each inside what the sliders allow.
        public void Clamp()
        {
            WaveGain = Math.Max(10, Math.Min(500, WaveGain));
            WaveGate = Math.Max(0, Math.Min(30, WaveGate));
            WaveHeight = Math.Max(6, Math.Min(28, WaveHeight));
            WaveCount = Math.Max(4, Math.Min(16, WaveCount));
            WaveDecay = Math.Max(5, Math.Min(100, WaveDecay));
            Scale = Math.Max(50, Math.Min(150, Scale));
            SlideMinutes = Math.Max(1, Math.Min(60, SlideMinutes));
            HoverDelay = Math.Max(0, Math.Min(800, HoverDelay));
            CloseDelay = Math.Max(100, Math.Min(3000, CloseDelay));
            TopGap = Math.Max(0, Math.Min(80, TopGap));
            PillShift = Math.Max(-600, Math.Min(600, PillShift));
            WidgetOffset = Math.Max(-1200, Math.Min(1200, WidgetOffset));
            WidgetWidth = Math.Max(140, Math.Min(480, WidgetWidth));
            PillWidth = Math.Max(200, Math.Min(360, PillWidth));
            LyricSize = Math.Max(14, Math.Min(26, LyricSize));
            HotkeyMods &= 15;
            if (HotkeyMods == 0 || HotkeyKey < 0x08 || HotkeyKey > 0xFE) { HotkeyMods = 3; HotkeyKey = 0x49; }
            if (Motion != "calm" && Motion != "smooth" && Motion != "bouncy") Motion = "smooth";
            if (OpenBy != "hover" && OpenBy != "click") OpenBy = "hover";
            if (Array.IndexOf(new[] { "auto", "left", "center", "right" }, WidgetAnchor) < 0) WidgetAnchor = "auto";
            if (Array.IndexOf(new[] { "clear", "frost", "accent", "outline" }, WidgetStyle) < 0) WidgetStyle = "frost";
            if (WidgetLines != "one") WidgetLines = "two";
            if (WidgetShape != "circle") WidgetShape = "square";
        }
    }

    static readonly string[] Accents = { "#FFB547", "#FF6B6B", "#FF7AB6", "#A78BFA", "#5AA9FF", "#3DDBD9", "#5EE08A", "#F2F2F2" };
    static readonly string[] AccentNames = { "Amber", "Coral", "Pink", "Violet", "Blue", "Cyan", "Green", "White" };

    const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    static readonly string PrefsFile = System.IO.Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Islet", "settings.txt");
    static readonly Color Amber = Color.FromRgb(0xFF, 0xB5, 0x47);

    readonly Prefs prefs = new Prefs();
    readonly TextBlock settingsNote = Text("", 11.5, Dim);
    Color? coverColor;
    Color appliedColor = Amber;

    void LoadPrefs()
    {
        try
        {
            if (!File.Exists(PrefsFile)) return;
            foreach (var line in File.ReadAllLines(PrefsFile))
            {
                var parts = line.Split(new[] { '=' }, 2);
                var field = typeof(Prefs).GetField(parts[0]);
                bool value;
                int number;
                if (field == null || parts.Length != 2) continue;
                if (field.FieldType == typeof(string)) field.SetValue(prefs, parts[1]);
                else if (field.FieldType == typeof(int)) { if (int.TryParse(parts[1], out number)) field.SetValue(prefs, number); }
                else if (bool.TryParse(parts[1], out value)) field.SetValue(prefs, value);
            }
            prefs.Clamp();
        }
        catch (IOException) { settingsNote.Text = "Could not read your saved settings. Using the defaults."; }
        catch (UnauthorizedAccessException) { settingsNote.Text = "Could not read your saved settings. Using the defaults."; }
    }

    bool SavePrefs()
    {
        try
        {
            Directory.CreateDirectory(System.IO.Path.GetDirectoryName(PrefsFile));
            var lines = Array.ConvertAll(typeof(Prefs).GetFields(), f => f.Name + "=" + f.GetValue(prefs));
            File.WriteAllLines(PrefsFile, lines);
            if (settingsNote.Text.StartsWith("Could not save.")) settingsNote.Text = "";
            return true;
        }
        catch (IOException) { settingsNote.Text = "Could not save. This change lasts until you quit."; }
        catch (UnauthorizedAccessException) { settingsNote.Text = "Could not save. This change lasts until you quit."; }
        return false;
    }

    static bool StartsWithWindows()
    {
        using (var key = Registry.CurrentUser.OpenSubKey(RunKey))
            return key != null && key.GetValue("Islet") != null;
    }

    void SetStartWithWindows(bool on)
    {
        try
        {
            using (var key = Registry.CurrentUser.CreateSubKey(RunKey))
            {
                if (on) key.SetValue("Islet", "\"" + System.Reflection.Assembly.GetExecutingAssembly().Location + "\"");
                else key.DeleteValue("Islet", false);
            }
            settingsNote.Text = "";
        }
        catch (UnauthorizedAccessException) { settingsNote.Text = "Windows did not allow changing the startup list."; }
    }

    Color ChosenAccent()
    {
        try { return (Color)ColorConverter.ConvertFromString(prefs.Accent); }
        catch (FormatException) { return Amber; }
    }

    void ApplyAccent()
    {
        var target = prefs.CoverColor && coverColor != null ? coverColor.Value : ChosenAccent();
        glass.Tinted = prefs.CoverColor && coverColor != null;
        if (target == appliedColor) return;
        appliedColor = target;
        accent.BeginAnimation(SolidColorBrush.ColorProperty, new ColorAnimation(target, TimeSpan.FromMilliseconds(500)));
    }

    // Hiding from captures also lets the glass stay live while the island is open.
    void ApplyCapture()
    {
        var handle = new System.Windows.Interop.WindowInteropHelper(this).Handle;
        bool hidden = SetWindowDisplayAffinity(handle, prefs.Screenshots ? 0u : 0x11u) && !prefs.Screenshots;
        glass.Captured = !hidden;
        if (widget != null)
            SetWindowDisplayAffinity(new System.Windows.Interop.WindowInteropHelper(widget).Handle, prefs.Screenshots ? 0u : 0x11u);
    }

    bool ApplyPrefs()
    {
        ApplyCapture();
        EnsureWidget();
        glass.Off = !prefs.Glass;
        glass.Clear = prefs.Clear;
        ApplyAccent();
        UpdateClock();
        if (!prefs.Clipboard) history.Clear();
        ShowClips(null);
        ShowShelf();
        statsRow.Visibility = prefs.Stats ? Visibility.Visible : Visibility.Collapsed;
        HideForFullscreen();
        LayoutLyrics();
        lyricKey = "?"; // search again, or clear the lines, on the next media read
        if (!prefs.Lyrics || !prefs.LyricsInPill) ShowLyric("", "", "");
        WantLyrics();
        Paint();
        return SavePrefs();
    }

    void BuildSettings()
    {
        if (screenRow.Parent != null) ((Panel)screenRow.Parent).Children.Remove(screenRow);
        settingsPage.Children.Clear();
        settingsPage.Margin = new Thickness(16, 4, 16, 14);
        settingsPage.Visibility = Visibility.Collapsed;

        var header = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 8) };
        header.Children.Add(IconButton("back", "Back", 32, 16, () => { if (settingsWindow != null) settingsWindow.Close(); else GoTo(mainPage); }));
        var heading = Text("Settings", 17, Ink);
        heading.FontWeight = FontWeights.SemiBold; heading.Margin = new Thickness(8, 0, 0, 0);
        header.Children.Add(heading);
        settingsPage.Children.Add(header);

        var names = new[] { "Look", "Place", "Strip", "Open", "More", "Windows", "Devices", "Profiles" };
        var pages = new StackPanel[names.Length];
        var tabs = new Button[names.Length];
        var tabRow = new UniformGrid { Columns = names.Length, Margin = new Thickness(0, 0, 0, 8) };
        Action markTabs = () =>
        {
            for (int i = 0; i < names.Length; i++)
            {
                bool on = i == settingsTab;
                pages[i].Visibility = on ? Visibility.Visible : Visibility.Collapsed;
                tabs[i].Background = on ? (Brush)accent : Raised;
                tabs[i].Foreground = on ? Surface : Ink;
                Label(tabs[i], names[i] + (on ? ", selected" : ""));
                tabs[i].ToolTip = null;
            }
        };
        for (int i = 0; i < names.Length; i++)
        {
            int index = i;
            pages[i] = new StackPanel();
            tabs[i] = Btn(names[i], () => { settingsTab = index;
                if (index == 6) BuildDevices(pages[index]);
                if (settingsScroll != null) settingsScroll.ScrollToTop(); else body.ScrollToTop();
                markTabs(); FadeIn(pages[index]); Refit(); });
            tabs[i].Padding = new Thickness(1);
            tabs[i].FontSize = 11.5;
            tabs[i].Margin = new Thickness(2, 0, 2, 0);
            tabRow.Children.Add(tabs[i]);
            settingsPage.Children.Add(pages[i]);
        }
        settingsPage.Children.Insert(1, tabRow);

        var look = pages[0];
        BuildPicker(look, "Liquid glass", "Classic black", () => prefs.Glass, v => prefs.Glass = v);
        var lookSwitches = new UniformGrid { Columns = 2 };
        Toggle(lookSwitches, "Clear glass", "Less frost", () => prefs.Clear, v => { prefs.Clear = v; ApplyPrefs(); });
        Toggle(lookSwitches, "Colour from album art", "Tint from the cover", () => prefs.CoverColor, v => { prefs.CoverColor = v; ApplyPrefs(); });
        Toggle(lookSwitches, "Show in screenshots", "Photos and screen share", () => prefs.Screenshots, v => { prefs.Screenshots = v; ApplyPrefs(); });
        Toggle(lookSwitches, "Waveform", "Configure from the tray", () => prefs.WaveEnabled, v => { prefs.WaveEnabled = v; ApplyPrefs(); });
        Toggle(lookSwitches, "New song pop-up", "When the track changes", () => prefs.SongPopup, v => { prefs.SongPopup = v; ApplyPrefs(); });
        Toggle(lookSwitches, "Volume pop-up", "When the level changes", () => prefs.VolumePopup, v => { prefs.VolumePopup = v; ApplyPrefs(); });
        Toggle(lookSwitches, "Lock key pop-up", "Caps Lock and Num Lock", () => prefs.KeyPopup, v => { prefs.KeyPopup = v; ApplyPrefs(); });
        Toggle(lookSwitches, "Clock in the pill", "While nothing plays", () => prefs.ShowClock, v => { prefs.ShowClock = v; ApplyPrefs(); });
        look.Children.Add(lookSwitches);
        Section(look, "Motion", null);
        Choices(look, new[] { "Calm", "Smooth", "Bouncy" }, new[] { "calm", "smooth", "bouncy" }, () => prefs.Motion, v => { prefs.Motion = v; ApplyPrefs(); });
        Section(look, "Accent", "Shown when the cover has no colour, or Colour from album art is off.");
        BuildSwatches(look);

        var place = pages[1];
        BuildPicker(place, "Top of screen", "In the taskbar", () => !prefs.InTaskbar, v => prefs.InTaskbar = !v);
        place.Children.Add(screenRow);
        BuildScreens();
        Slider(place, "Island scale", 50, 150, 5, () => prefs.Scale, v => prefs.Scale = v, v => v + "%", ScheduleScale);
        Section(place, "Top of screen", null);
        Slider(place, "Distance from the top", 0, 80, 2, () => prefs.TopGap, v => prefs.TopGap = v, v => v + " px", ApplyLayout);
        Slider(place, "Shift sideways", -600, 600, 10, () => prefs.PillShift, v => prefs.PillShift = v, v => v == 0 ? "Centred" : v + " px", ApplyLayout);
        Slider(place, "Pill width", 200, 360, 10, () => prefs.PillWidth, v => prefs.PillWidth = v, v => v + " px", ApplyLayout);
        var placeSwitches = new UniformGrid { Columns = 2, Margin = new Thickness(0, 6, 0, 0) };
        Toggle(placeSwitches, "Hide in fullscreen", "Games and films", () => prefs.HideFullscreen, v => { prefs.HideFullscreen = v; ApplyPrefs(); });
        Toggle(placeSwitches, "Hide when idle", "Nothing playing, no timer", () => prefs.HideIdle, v => { prefs.HideIdle = v; ApplyPrefs(); });
        place.Children.Add(placeSwitches);

        var strip = pages[2];
        Section(strip, "Where it sits", "Drag the strip to put it anywhere on the taskbar. Right-click it to lock or unlock.");
        Choices(strip, new[] { "Auto", "Left", "Centre", "Right" }, new[] { "auto", "left", "center", "right" },
            () => prefs.WidgetAnchor, v => { prefs.WidgetAnchor = v; prefs.WidgetOffset = 0; ApplyPrefs(); });
        Slider(strip, "Nudge along the taskbar", -1200, 1200, 10, () => prefs.WidgetOffset, v => prefs.WidgetOffset = v, v => v == 0 ? "None" : v + " px", ApplyLayout);
        Slider(strip, "Strip width", 140, 480, 10, () => prefs.WidgetWidth, v => prefs.WidgetWidth = v, v => v + " px", ApplyLayout);
        Section(strip, "Style", null);
        Choices(strip, new[] { "Clear", "Frost", "Accent", "Outline" }, new[] { "clear", "frost", "accent", "outline" },
            () => prefs.WidgetStyle, v => { prefs.WidgetStyle = v; ApplyPrefs(); });
        Choices(strip, new[] { "Two lines", "One line" }, new[] { "two", "one" }, () => prefs.WidgetLines, v => { prefs.WidgetLines = v; ApplyPrefs(); });
        Choices(strip, new[] { "Rounded cover", "Round cover" }, new[] { "square", "circle" }, () => prefs.WidgetShape, v => { prefs.WidgetShape = v; ApplyPrefs(); });
        var stripSwitches = new UniformGrid { Columns = 2 };
        Toggle(stripSwitches, "Lock position", "Dragging does nothing", () => prefs.WidgetLock, v => { prefs.WidgetLock = v; ApplyPrefs(); });
        Toggle(stripSwitches, "Progress line", "Song position along the bottom", () => prefs.WidgetProgress, v => { prefs.WidgetProgress = v; ApplyPrefs(); });
        Toggle(stripSwitches, "Cover", "Album art on the strip", () => prefs.WidgetCover, v => { prefs.WidgetCover = v; ApplyPrefs(); });
        Toggle(stripSwitches, "Title and artist", "The words on the strip", () => prefs.WidgetText, v => { prefs.WidgetText = v; ApplyPrefs(); });
        Toggle(stripSwitches, "Play button", "On the strip", () => prefs.WidgetPlay, v => { prefs.WidgetPlay = v; ApplyPrefs(); });
        strip.Children.Add(stripSwitches);

        var open = pages[3];
        Section(open, "Open the island by", "In hover mode a click opens it at once. Ctrl+Alt+I works in both.");
        Choices(open, new[] { "Hover", "Click" }, new[] { "hover", "click" }, () => prefs.OpenBy, v => { prefs.OpenBy = v; ApplyPrefs(); });
        Slider(open, "Hover wait", 0, 800, 10, () => prefs.HoverDelay, v => prefs.HoverDelay = v, v => v == 0 ? "None" : v + " ms", null);
        Slider(open, "Close delay", 100, 3000, 50, () => prefs.CloseDelay, v => prefs.CloseDelay = v, v => (v / 1000.0).ToString("0.0") + " s", null);
        BuildShortcut(open);
        var openSwitches = new UniformGrid { Columns = 2, Margin = new Thickness(0, 6, 0, 0) };
        Toggle(openSwitches, "Start with Windows", "Open at sign in", StartsWithWindows, SetStartWithWindows);
        open.Children.Add(openSwitches);

        var more = pages[4];
        var moreSwitches = new UniformGrid { Columns = 2 };
        Toggle(moreSwitches, "Clipboard history", "Off also forgets it", () => prefs.Clipboard, v => { prefs.Clipboard = v; ApplyPrefs(); });
        Toggle(moreSwitches, "Lyrics", "Sends song to lrclib.net", () => prefs.Lyrics, v => { prefs.Lyrics = v; ApplyPrefs(); });
        Toggle(moreSwitches, "Lyrics in the pill", "While closed", () => prefs.LyricsInPill, v => { prefs.LyricsInPill = v; ApplyPrefs(); });
        Toggle(moreSwitches, "Lines around the lyric", "The one before and after", () => prefs.LyricContext, v => { prefs.LyricContext = v; ApplyPrefs(); });
        Toggle(moreSwitches, "Light up as it is sung", "Fills the line with time", () => prefs.LyricSweep, v => { prefs.LyricSweep = v; ApplyPrefs(); });
        Toggle(moreSwitches, "System readings", "CPU, memory, network", () => prefs.Stats, v => { prefs.Stats = v; ApplyPrefs(); });
        Toggle(moreSwitches, "File shelf", "Drag files in and out", () => prefs.Shelf, v => { prefs.Shelf = v; ApplyPrefs(); });
        more.Children.Add(moreSwitches);
        Slider(more, "Lyric size", 14, 26, 1, () => prefs.LyricSize, v => prefs.LyricSize = v, v => v + " pt", LayoutLyrics);
        Connection(more, "Tarn", "Like, shuffle, repeat and up next");
        BuildUpdates(more);
        BuildTweaks(pages[5]);
        devicesPage = pages[6];
        BuildProfiles(pages[7]);

        markTabs();
        settingsNote.Margin = new Thickness(8, 4, 8, 0);
        settingsNote.TextWrapping = TextWrapping.Wrap;
        settingsPage.Children.Insert(2, settingsNote);
    }

    bool shortcutBound;
    StackPanel devicesPage;
    readonly System.Windows.Threading.DispatcherTimer scaleDelay = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromMilliseconds(180) };
    void ScheduleScale()
    {
        scaleDelay.Stop();
        scaleDelay.Tick -= ResizeIsland;
        scaleDelay.Tick += ResizeIsland;
        scaleDelay.Start();
    }

    void ResizeIsland(object sender, EventArgs e)
    {
        if (Mouse.Captured != null) return;
        scaleDelay.Stop();
        StartGlass();
        ApplyLayout();
        Refit();
        holdUntil = DateTime.Now.AddSeconds(4);
    }

    void Notice(string message)
    {
        settingsNote.Text = message;
        Refit();
    }

    void Actions(Panel into, string a, Action first, string b, Action second, string c, Action third)
    {
        var row = new UniformGrid { Columns = 3 };
        foreach (var button in new[] { Btn(a, first), Btn(b, second), Btn(c, third) })
        {
            button.Margin = new Thickness(2);
            row.Children.Add(button);
        }
        into.Children.Add(row);
    }

    int settingsTab;
    Button shortcutButton;
    bool capturing;

    void ShowShortcut()
    {
        shortcutButton.Content = capturing ? "Press the keys, Esc cancels" : ShortcutText(prefs.HotkeyMods, prefs.HotkeyKey);
        Label(shortcutButton, "Keyboard shortcut: " + shortcutButton.Content + ". Press Enter to change it");
        shortcutButton.ToolTip = null;
    }

    void BuildShortcut(Panel into)
    {
        Section(into, "Keyboard shortcut", "Opens and closes the island from anywhere. Needs Ctrl, Alt, Shift or Win.");
        var row = new DockPanel { Margin = new Thickness(0, 0, 0, 4) };
        var reset = Btn("Reset", () => { prefs.HotkeyMods = 3; prefs.HotkeyKey = 0x49; capturing = false; ApplyShortcut(); });
        reset.Width = 80; reset.Margin = new Thickness(6, 0, 2, 0);
        DockPanel.SetDock(reset, Dock.Right);
        shortcutButton = Btn("", () => { capturing = true; ShowShortcut(); });
        shortcutButton.Margin = new Thickness(2, 0, 0, 0);
        row.Children.Add(reset); row.Children.Add(shortcutButton);
        into.Children.Add(row);
        ShowShortcut();
        if (shortcutBound) return;
        shortcutBound = true;
        PreviewKeyDown += CaptureShortcut;
        Deactivated += delegate { if (capturing) { capturing = false; ShowShortcut(); } };
    }

    void ApplyShortcut()
    {
        settingsNote.Text = RegisterShortcut() ? "" : ShortcutText(prefs.HotkeyMods, prefs.HotkeyKey) + " is taken by another app.";
        SavePrefs();
        ShowShortcut();
    }

    void CaptureShortcut(object sender, KeyEventArgs e)
    {
        if (!capturing) return;
        e.Handled = true;
        var key = e.Key == Key.System ? e.SystemKey : e.Key;
        if (key == Key.Escape) { capturing = false; ShowShortcut(); return; }
        if (key == Key.LeftCtrl || key == Key.RightCtrl || key == Key.LeftAlt || key == Key.RightAlt || key == Key.LeftShift || key == Key.RightShift
            || key == Key.LWin || key == Key.RWin || key == Key.System || key == Key.None) return;
        int mods = (Keyboard.Modifiers.HasFlag(ModifierKeys.Alt) ? 1 : 0) | (Keyboard.Modifiers.HasFlag(ModifierKeys.Control) ? 2 : 0)
            | (Keyboard.Modifiers.HasFlag(ModifierKeys.Shift) ? 4 : 0) | (Keyboard.Modifiers.HasFlag(ModifierKeys.Windows) ? 8 : 0);
        if (mods == 0) { settingsNote.Text = "Hold Ctrl, Alt, Shift or Win with the key."; return; }
        int oldMods = prefs.HotkeyMods, oldKey = prefs.HotkeyKey;
        prefs.HotkeyMods = mods; prefs.HotkeyKey = KeyInterop.VirtualKeyFromKey(key);
        capturing = false;
        if (!RegisterShortcut())
        {
            string taken = ShortcutText(mods, prefs.HotkeyKey);
            prefs.HotkeyMods = oldMods; prefs.HotkeyKey = oldKey;
            RegisterShortcut();
            settingsNote.Text = taken + " is taken by another app.";
            ShowShortcut();
            return;
        }
        settingsNote.Text = "";
        SavePrefs();
        ShowShortcut();
    }

    // Moves the strip and the island to match a slider while it is dragged.
    void ApplyLayout()
    {
        EnsureWidget();
        if (!expanded && banner == None && Math.Abs(wideGoal - PillWidth()) > 1) MoveTo(PillWidth(), Bar);
        Paint();
    }

    void Section(Panel into, string heading, string hint)
    {
        var label = Text(heading, 12, Ink);
        label.FontWeight = FontWeights.SemiBold;
        label.Margin = new Thickness(8, 10, 8, hint == null ? 4 : 0);
        into.Children.Add(label);
        if (hint == null) return;
        var note = Text(hint, 11, Dim);
        note.TextWrapping = TextWrapping.Wrap; note.Margin = new Thickness(8, 1, 8, 5);
        into.Children.Add(note);
    }

    // A row of choices, the chosen one filled with the accent.
    void Choices(Panel into, string[] names, string[] values, Func<string> get, Action<string> set)
    {
        var row = new UniformGrid { Columns = names.Length, Margin = new Thickness(0, 0, 0, 6) };
        var buttons = new Button[names.Length];
        Action mark = () =>
        {
            for (int i = 0; i < names.Length; i++)
            {
                bool on = values[i] == get();
                buttons[i].Background = on ? (Brush)accent : Raised;
                buttons[i].Foreground = on ? Surface : Ink;
                Label(buttons[i], names[i] + (on ? ", selected" : ""));
                buttons[i].ToolTip = null;
            }
        };
        for (int i = 0; i < names.Length; i++)
        {
            int index = i;
            buttons[i] = Btn(names[i], () => { set(values[index]); mark(); });
            buttons[i].Margin = new Thickness(2, 0, 2, 0);
            row.Children.Add(buttons[i]);
        }
        mark();
        into.Children.Add(row);
    }

    void BuildSwatches(Panel into)
    {
        var row = new UniformGrid { Columns = Accents.Length, Margin = new Thickness(0, 0, 0, 4) };
        var buttons = new Button[Accents.Length];
        Action mark = () =>
        {
            for (int i = 0; i < Accents.Length; i++)
            {
                bool on = string.Equals(prefs.Accent, Accents[i], StringComparison.OrdinalIgnoreCase);
                buttons[i].Content = on ? new Ellipse { Width = 8, Height = 8, Fill = Surface } : null;
                Label(buttons[i], AccentNames[i] + (on ? ", selected" : ""));
                buttons[i].ToolTip = AccentNames[i];
            }
        };
        for (int i = 0; i < Accents.Length; i++)
        {
            int index = i;
            buttons[i] = Btn(null, () => { prefs.Accent = Accents[index]; ApplyAccent(); SavePrefs(); mark(); });
            buttons[i].Background = Hex(Accents[i]);
            buttons[i].Tag = new CornerRadius(15);
            buttons[i].Height = 30; buttons[i].Margin = new Thickness(3, 0, 3, 0);
            row.Children.Add(buttons[i]);
        }
        mark();
        into.Children.Add(row);
    }

    // A drag bar with the arrow keys, Home, End and Page keys as the keyboard route. live runs while moving.
    void Slider(Panel into, string label, int min, int max, int step, Func<int> read, Action<int> write, Func<int, string> show, Action live)
    {
        var value = Text("", 12, Dim);
        var head = new DockPanel { Margin = new Thickness(8, 6, 8, 2) };
        DockPanel.SetDock(value, Dock.Right);
        head.Children.Add(value);
        head.Children.Add(Text(label, 12.5, Ink));

        var rail = new Border { Height = 6, CornerRadius = new CornerRadius(3), Background = Raised, VerticalAlignment = VerticalAlignment.Center };
        var fill = new Border { Height = 6, CornerRadius = new CornerRadius(3), Background = accent,
            HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Center };
        var thumb = new Ellipse { Width = 16, Height = 16, Fill = Brushes.White, HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Center };
        var track = new Grid { Height = 24, Background = Brushes.Transparent, Focusable = true, FocusVisualStyle = null, Cursor = System.Windows.Input.Cursors.Hand };
        track.Children.Add(rail); track.Children.Add(fill); track.Children.Add(thumb);
        var frame = new Border { BorderThickness = new Thickness(2), CornerRadius = new CornerRadius(10), BorderBrush = Brushes.Transparent,
            Margin = new Thickness(6, 0, 6, 4), Child = track };

        Action draw = () =>
        {
            double span = Math.Max(0, track.ActualWidth - 16);
            double at = (Math.Max(min, Math.Min(max, read())) - min) / (double)(max - min) * span;
            thumb.Margin = new Thickness(at, 0, 0, 0);
            fill.Width = at + 8;
            value.Text = show(read());
            System.Windows.Automation.AutomationProperties.SetName(track, label + ", " + value.Text);
        };
        Action<int> set = v =>
        {
            v = Math.Max(min, Math.Min(max, v));
            if (v == read()) return;
            write(v);
            if (live != null) live();
            draw();
        };
        Action<double> fromX = x =>
        {
            double span = Math.Max(1, track.ActualWidth - 16);
            double f = Math.Max(0, Math.Min(1, (x - 8) / span));
            set(min + (int)Math.Round(f * (max - min) / step) * step);
        };

        track.SizeChanged += delegate { draw(); };
        track.MouseLeftButtonDown += (s, e) => { track.Focus(); track.CaptureMouse(); fromX(e.GetPosition(track).X); e.Handled = true; };
        track.MouseMove += (s, e) => { if (track.IsMouseCaptured) fromX(e.GetPosition(track).X); };
        track.MouseLeftButtonUp += delegate { if (track.IsMouseCaptured) { track.ReleaseMouseCapture(); SavePrefs(); } };
        track.GotKeyboardFocus += delegate { frame.BorderBrush = Ink; };
        track.LostKeyboardFocus += delegate { frame.BorderBrush = Brushes.Transparent; };
        track.KeyDown += (s, e) =>
        {
            int now = read();
            switch (e.Key)
            {
                case Key.Left: case Key.Down: set(now - step); break;
                case Key.Right: case Key.Up: set(now + step); break;
                case Key.PageDown: set(now - step * 5); break;
                case Key.PageUp: set(now + step * 5); break;
                case Key.Home: set(min); break;
                case Key.End: set(max); break;
                default: return;
            }
            SavePrefs();
            e.Handled = true;
        };
        draw();
        into.Children.Add(head);
        into.Children.Add(frame);
    }

    // Two choices side by side, the chosen one filled with the accent.
    void BuildPicker(Panel into, string first, string second, Func<bool> isFirst, Action<bool> setFirst)
    {
        var row = new UniformGrid { Columns = 2, Margin = new Thickness(0, 0, 0, 6) };
        Button one = null, two = null;
        Action mark = () =>
        {
            foreach (var pair in new[] { new { Button = one, On = isFirst(), Name = first }, new { Button = two, On = !isFirst(), Name = second } })
            {
                pair.Button.Background = pair.On ? (Brush)accent : Raised;
                pair.Button.Foreground = pair.On ? Surface : Ink;
                Label(pair.Button, pair.Name + (pair.On ? ", selected" : ""));
                pair.Button.ToolTip = null;
            }
        };
        one = Btn(first, () => { setFirst(true); ApplyPrefs(); mark(); });
        two = Btn(second, () => { setFirst(false); ApplyPrefs(); mark(); });
        one.Margin = new Thickness(0, 0, 3, 0); two.Margin = new Thickness(3, 0, 0, 0);
        row.Children.Add(one); row.Children.Add(two);
        mark();
        into.Children.Add(row);
    }

    void Connection(Panel into, string name, string hint)
    {
        var words = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        words.Children.Add(Text(name, 13, Ink));
        var state = Text("", 11, Dim);
        words.Children.Add(state);

        Button action = null;
        Action mark = () =>
        {
            bool linked = tarn != null;
            action.Content = linked ? "Disconnect" : "Connect";
            state.Text = linked ? "Connected" : hint;
            Label(action, (linked ? "Disconnect " : "Connect ") + name);
            action.ToolTip = linked ? null : "Reads the connection text you copied from " + name + ".";
        };
        action = Btn("Connect", () =>
        {
            settingsNote.Text = "";
            if (tarn != null) Disconnect();
            else settingsNote.Text = Connect();
            mark();
            Refit();
        });
        action.Width = 96;
        mark();

        var row = new DockPanel { Margin = new Thickness(8, 8, 0, 0) };
        DockPanel.SetDock(action, Dock.Right);
        row.Children.Add(action);
        row.Children.Add(words);
        into.Children.Add(row);
    }

    void Toggle(Panel into, string label, string hint, Func<bool> read, Action<bool> write)
    {
        var slide = new TranslateTransform(read() ? 16 : 0, 0);
        var knob = new Ellipse { Width = 18, Height = 18, Fill = read() ? Surface : Brushes.White, HorizontalAlignment = HorizontalAlignment.Left,
            Margin = new Thickness(3, 0, 0, 0), RenderTransform = slide };
        var rail = new Border { Width = 40, Height = 24, CornerRadius = new CornerRadius(12), Child = knob,
            Background = read() ? (Brush)accent : Raised, VerticalAlignment = VerticalAlignment.Center };

        var words = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        words.Children.Add(new TextBlock { Text = label, FontSize = 12.5, Foreground = Ink, TextTrimming = TextTrimming.CharacterEllipsis });
        words.Children.Add(new TextBlock { Text = hint, FontSize = 10.5, Foreground = Dim, TextTrimming = TextTrimming.CharacterEllipsis });

        var row = new DockPanel();
        DockPanel.SetDock(rail, Dock.Right);
        row.Children.Add(rail);
        row.Children.Add(words);

        Button button = null;
        Action refresh = () =>
        {
            bool on = read();
            rail.Background = on ? (Brush)accent : Raised;
            knob.Fill = on ? Surface : Brushes.White;
            slide.BeginAnimation(TranslateTransform.XProperty, new DoubleAnimation(on ? 16 : 0, TimeSpan.FromMilliseconds(260))
                { EasingFunction = new BackEase { Amplitude = 0.5 } });
            Label(button, label + (on ? ", on" : ", off"));
            button.ToolTip = null;
        };
        button = Btn(row, () => { write(!read()); refresh(); });
        Window host = null;
        EventHandler activate = delegate { refresh(); };
        button.Loaded += delegate {
            host = Window.GetWindow(button);
            if (host != null) host.Activated += activate;
            refresh();
        };
        button.Unloaded += delegate {
            if (host != null) host.Activated -= activate;
            host = null;
        };
        button.Background = Brushes.Transparent;
        button.HorizontalContentAlignment = HorizontalAlignment.Stretch;
        button.MinHeight = 42;
        Label(button, label + (read() ? ", on" : ", off"));
        button.ToolTip = null;
        into.Children.Add(button);
    }

    void ShowPage(Panel page)
    {
        body.ScrollToTop();
        foreach (var other in new Panel[] { mainPage, settingsPage })
            if (other != settingsPage || settingsWindow == null) other.Visibility = other == page ? Visibility.Visible : Visibility.Collapsed;
    }

    // Slides the other page in while the island springs to its height.
    void GoTo(Panel page)
    {
        if (page == settingsPage && settingsWindow != null) { OpenSettingsWindow(); return; }
        if (!expanded) return; // a closed island has no page to measure or slide
        body.ScrollToTop();
        if (page == settingsPage) BuildSettings();
        if (page == settingsPage && settingsTab == 6) BuildDevices(devicesPage);
        ShowPage(page);
        var slide = new TranslateTransform();
        page.RenderTransform = slide;
        slide.BeginAnimation(TranslateTransform.XProperty, new DoubleAnimation(page == mainPage ? -40 : 40, 0, TimeSpan.FromMilliseconds(320))
            { EasingFunction = new CubicEase() });
        FadeIn(page);
        Refit();
    }
}
