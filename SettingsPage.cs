using System;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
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
            Clipboard = true, Lyrics = true, LyricsInPill = true, Screenshots = true, InTaskbar = false, Spectrum = true, HideFullscreen = true, Stats = true, Shelf = true, KeyPopup = true;
        public string Monitor = ""; // empty for the main screen, "mouse", or a device name
    }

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
                var parts = line.Split('=');
                var field = typeof(Prefs).GetField(parts[0]);
                bool value;
                if (field == null || parts.Length != 2) continue;
                if (field.FieldType == typeof(string)) field.SetValue(prefs, parts[1]);
                else if (bool.TryParse(parts[1], out value)) field.SetValue(prefs, value);
            }
        }
        catch (IOException) { settingsNote.Text = "Could not read your saved settings. Using the defaults."; }
        catch (UnauthorizedAccessException) { settingsNote.Text = "Could not read your saved settings. Using the defaults."; }
    }

    void SavePrefs()
    {
        try
        {
            Directory.CreateDirectory(System.IO.Path.GetDirectoryName(PrefsFile));
            var lines = Array.ConvertAll(typeof(Prefs).GetFields(), f => f.Name + "=" + f.GetValue(prefs));
            File.WriteAllLines(PrefsFile, lines);
            settingsNote.Text = "";
        }
        catch (IOException) { settingsNote.Text = "Could not save. This change lasts until you quit."; }
        catch (UnauthorizedAccessException) { settingsNote.Text = "Could not save. This change lasts until you quit."; }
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

    void ApplyAccent()
    {
        var target = prefs.CoverColor && coverColor != null ? coverColor.Value : Amber;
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

    void ApplyPrefs()
    {
        ApplyCapture();
        EnsureWidget();
        glass.Off = !prefs.Glass;
        glass.Clear = prefs.Clear;
        ApplyAccent();
        if (!prefs.Clipboard) history.Clear();
        ShowClips(null);
        ShowShelf();
        statsRow.Visibility = prefs.Stats ? Visibility.Visible : Visibility.Collapsed;
        HideForFullscreen();
        lyricKey = "?"; // search again, or clear the lines, on the next media read
        if (!prefs.Lyrics || !prefs.LyricsInPill) ShowLyric("", "", "");
        WantLyrics();
        Paint();
        SavePrefs();
    }

    void BuildSettings()
    {
        settingsPage.Margin = new Thickness(16, 4, 16, 14);
        settingsPage.Visibility = Visibility.Collapsed;

        var header = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 8) };
        header.Children.Add(IconButton("back", "Back", 32, 16, () => GoTo(mainPage)));
        var heading = Text("Settings", 17, Ink);
        heading.FontWeight = FontWeights.SemiBold; heading.Margin = new Thickness(8, 0, 0, 0);
        header.Children.Add(heading);
        settingsPage.Children.Add(header);

        BuildPicker("Liquid glass", "Classic black", () => prefs.Glass, v => prefs.Glass = v);
        BuildPicker("Top of screen", "In the taskbar", () => !prefs.InTaskbar, v => prefs.InTaskbar = !v);
        settingsPage.Children.Add(screenRow);
        BuildScreens();

        var switches = new UniformGrid { Columns = 2, Margin = new Thickness(0, 6, 0, 0) };
        Toggle(switches, "Start with Windows", "Open at sign in", StartsWithWindows, SetStartWithWindows);
        Toggle(switches, "Clear glass", "Less frost", () => prefs.Clear, v => { prefs.Clear = v; ApplyPrefs(); });
        Toggle(switches, "Colour from album art", "Tint from the cover", () => prefs.CoverColor, v => { prefs.CoverColor = v; ApplyPrefs(); });
        Toggle(switches, "New song pop-up", "When the track changes", () => prefs.SongPopup, v => { prefs.SongPopup = v; ApplyPrefs(); });
        Toggle(switches, "Volume pop-up", "When the level changes", () => prefs.VolumePopup, v => { prefs.VolumePopup = v; ApplyPrefs(); });
        Toggle(switches, "Clipboard history", "Off also forgets it", () => prefs.Clipboard, v => { prefs.Clipboard = v; ApplyPrefs(); });
        Toggle(switches, "Lyrics", "Sends song to lrclib.net", () => prefs.Lyrics, v => { prefs.Lyrics = v; ApplyPrefs(); });
        Toggle(switches, "Lyrics in the pill", "While closed", () => prefs.LyricsInPill, v => { prefs.LyricsInPill = v; ApplyPrefs(); });
        Toggle(switches, "Show in screenshots", "Photos and screen share", () => prefs.Screenshots, v => { prefs.Screenshots = v; ApplyPrefs(); });
        Toggle(switches, "Equalizer by frequency", "Bars go from bass to treble", () => prefs.Spectrum, v => { prefs.Spectrum = v; ApplyPrefs(); });
        Toggle(switches, "Hide in fullscreen", "Games and films", () => prefs.HideFullscreen, v => { prefs.HideFullscreen = v; ApplyPrefs(); });
        Toggle(switches, "System readings", "CPU, memory, network", () => prefs.Stats, v => { prefs.Stats = v; ApplyPrefs(); });
        Toggle(switches, "File shelf", "Drag files in and out", () => prefs.Shelf, v => { prefs.Shelf = v; ApplyPrefs(); });
        Toggle(switches, "Lock key pop-up", "Caps Lock and Num Lock", () => prefs.KeyPopup, v => { prefs.KeyPopup = v; ApplyPrefs(); });
        settingsPage.Children.Add(switches);

        Connection("Tarn", "Like, shuffle, repeat and up next", true);
        Connection("Azalea", "Your servers, one click to copy ssh", false);

        settingsNote.Margin = new Thickness(8, 4, 8, 0);
        settingsNote.TextWrapping = TextWrapping.Wrap;
        settingsPage.Children.Add(settingsNote);
    }

    // Two choices side by side, the chosen one filled with the accent.
    void BuildPicker(string first, string second, Func<bool> isFirst, Action<bool> setFirst)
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
        settingsPage.Children.Add(row);
    }

    void Connection(string name, string hint, bool isTarn)
    {
        var words = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        words.Children.Add(Text(name, 13, Ink));
        var state = Text("", 11, Dim);
        words.Children.Add(state);

        Button action = null;
        Action mark = () =>
        {
            bool linked = isTarn ? tarn != null : azalea != null;
            action.Content = linked ? "Disconnect" : "Connect";
            state.Text = linked ? "Connected" : hint;
            Label(action, (linked ? "Disconnect " : "Connect ") + name);
            action.ToolTip = linked ? null : "Reads the connection text you copied from " + name + ".";
        };
        action = Btn("Connect", () =>
        {
            settingsNote.Text = "";
            if (isTarn ? tarn != null : azalea != null) Disconnect(isTarn);
            else settingsNote.Text = Connect(isTarn);
            mark();
            Refit();
        });
        action.Width = 96;
        mark();

        var row = new DockPanel { Margin = new Thickness(8, 8, 0, 0) };
        DockPanel.SetDock(action, Dock.Right);
        row.Children.Add(action);
        row.Children.Add(words);
        settingsPage.Children.Add(row);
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
        button = Btn(row, () =>
        {
            write(!read());
            bool on = read();
            rail.Background = on ? (Brush)accent : Raised;
            knob.Fill = on ? Surface : Brushes.White;
            slide.BeginAnimation(TranslateTransform.XProperty, new DoubleAnimation(on ? 16 : 0, TimeSpan.FromMilliseconds(260))
                { EasingFunction = new BackEase { Amplitude = 0.5 } });
            Label(button, label + (on ? ", on" : ", off"));
            button.ToolTip = null;
        });
        button.Background = Brushes.Transparent;
        button.HorizontalContentAlignment = HorizontalAlignment.Stretch;
        button.MinHeight = 42;
        Label(button, label + (read() ? ", on" : ", off"));
        button.ToolTip = null;
        into.Children.Add(button);
    }

    void ShowPage(Panel page)
    {
        foreach (var other in new Panel[] { mainPage, settingsPage, azaleaPage })
            other.Visibility = other == page ? Visibility.Visible : Visibility.Collapsed;
    }

    // Slides the other page in while the island springs to its height.
    void GoTo(Panel page)
    {
        if (!expanded) return; // a closed island has no page to measure or slide
        if (page == settingsPage) BuildScreens(); // monitors may have been plugged in
        ShowPage(page);
        var slide = new TranslateTransform();
        page.RenderTransform = slide;
        slide.BeginAnimation(TranslateTransform.XProperty, new DoubleAnimation(page == mainPage ? -40 : 40, 0, TimeSpan.FromMilliseconds(320))
            { EasingFunction = new CubicEase() });
        FadeIn(page);
        Refit();
    }
}
