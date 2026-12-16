using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Shapes;

partial class Islet
{
    Window waveWindow;
    StackPanel preview;
    TextBlock waveStatus;
    string playerId = "", lastSource;
    readonly double[] historyLevels = new double[16];

    string PlayerProcess()
    {
        if (string.IsNullOrEmpty(playerId) || !playing) return "";
        var exact = Audio.PlayerName(playerId);
        if (exact != null) return exact;
        if (playerId.StartsWith("Spotify", StringComparison.OrdinalIgnoreCase)) return "Spotify";
        if (playerId.StartsWith("Microsoft.ZuneMusic", StringComparison.OrdinalIgnoreCase)) return "Microsoft.Media.Player";
        if (playerId.StartsWith("Microsoft.MicrosoftEdge", StringComparison.OrdinalIgnoreCase)) return "msedge";
        if (playerId.StartsWith("Chrome", StringComparison.OrdinalIgnoreCase)) return "chrome";
        try
        {
            string name = System.IO.Path.GetFileName(playerId);
            return name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) ? name.Substring(0, name.Length - 4) : name;
        }
        catch (ArgumentException) { return ""; }
    }

    void MakeBars(StackPanel panel, bool large)
    {
        panel.Children.Clear();
        panel.Height = large ? 76 : prefs.WaveHeight;
        for (int i = 0; i < prefs.WaveCount; i++)
        {
            double width = large ? 10 : 3;
            double radius = prefs.WaveRound ? width / 2 : 0;
            panel.Children.Add(new Rectangle { Width = width, Height = 2, RadiusX = radius, RadiusY = radius,
                Fill = prefs.WaveAccent ? (Brush)accent : Ink, Margin = new Thickness(large ? 3 : 1, 0, large ? 3 : 1, 0),
                VerticalAlignment = VerticalAlignment.Center });
        }
    }

    void UpdateWaveVisibility()
    {
        bars.Visibility = prefs.WaveEnabled && prefs.WavePill && (playing || prefs.WaveIdle)
            ? Visibility.Visible : Visibility.Collapsed;
    }

    void UpdateWave()
    {
        UpdateWaveVisibility();
        bool output = prefs.WaveSource == "output";
        bool active = prefs.WaveEnabled && (bars.IsVisible || preview != null);
        string source = output ? prefs.WaveOutput : prefs.WaveSource == "app" ? prefs.WaveApp : PlayerProcess();
        string key = prefs.WaveSource + "|" + source;
        if (key != lastSource || !active)
        {
            if (lastSource != null)
            {
                Array.Clear(historyLevels, 0, historyLevels.Length);
                foreach (Rectangle bar in bars.Children) bar.Height = 2;
                if (preview != null) foreach (Rectangle bar in preview.Children) bar.Height = 2;
            }
            lastSource = active ? key : null;
        }
        spectrum.Output = prefs.WaveOutput;
        spectrum.Want = active && output;
        if (!active && preview == null) return;
        var bands = spectrum.Want ? spectrum.Bands() : null;
        double peak = !active || output ? 0 : Audio.AppPeak(source);
        if (waveStatus != null) waveStatus.Text = !active ? "Waveform off" : output ? "Output mix · includes calls and other apps"
            : source == "" ? "Waiting for a player or app" : Audio.HasMeter(source) ? "App level · " + source
            : "No matching session. Select the player under App.";
        Array.Copy(historyLevels, 1, historyLevels, 0, 15);
        historyLevels[15] = peak;
        for (int i = 0; i < prefs.WaveCount; i++)
        {
            int index = i * 4 / prefs.WaveCount;
            double level = output ? (bands == null ? 0 : bands[index]) : historyLevels[16 - prefs.WaveCount + i];
            double strength = double.IsNaN(level) || level <= prefs.WaveGate / 100.0 ? 0 : Math.Min(1, level * prefs.WaveGain / 100.0);
            DrawLevel(bars, i, strength);
            if (preview != null) DrawLevel(preview, i, strength);
        }
    }

    void DrawLevel(StackPanel panel, int index, double level)
    {
        var bar = (Rectangle)panel.Children[index];
        double target = 2 + (panel.Height - 2) * level;
        bar.Height = prefs.WaveSmooth && target < bar.Height ? bar.Height + (target - bar.Height) * prefs.WaveDecay / 100.0 : target;
    }

    void OpenWaveform()
    {
        if (waveWindow != null) { waveWindow.WindowState = WindowState.Normal; waveWindow.Activate(); return; }
        var content = new StackPanel { Margin = new Thickness(20, 12, 20, 18) };
        waveWindow = new Window { Title = "Islet  ·  Waveform", Width = 480, Height = 710, MinWidth = 390, MinHeight = 340,
            FontFamily = FontFamily, Foreground = Ink, Background = Surface, WindowStartupLocation = WindowStartupLocation.CenterScreen,
            Content = new ScrollViewer { Content = content, VerticalScrollBarVisibility = ScrollBarVisibility.Auto } };
        waveWindow.Closed += delegate { waveWindow = null; preview = null; waveStatus = null; };
        content.Children.Add(Text("Waveform", 21, Ink));
        preview = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center };
        content.Children.Add(new Border { Background = Card, Padding = new Thickness(8), CornerRadius = new CornerRadius(14),
            Margin = new Thickness(0, 12, 0, 6), Child = preview });
        waveStatus = Text("", 12, Dim);
        content.Children.Add(waveStatus);
        Action redraw = () => { MakeBars(bars, false); MakeBars(preview, true); };
        redraw();
        Section(content, "Audio source", "Player and App use per-app levels on the default output. Output shows four frequency bands.");
        var sources = new StackPanel();
        Action refresh = null;
        refresh = () => {
            sources.Children.Clear();
            if (prefs.WaveSource == "player") return;
            bool output = prefs.WaveSource == "output";
            var list = new ComboBox { MinHeight = 30, Margin = new Thickness(2, 6, 2, 2) };
            Action<string,string> add = (id, name) => {
                var item = new ComboBoxItem { Content = name, Tag = id };
                list.Items.Add(item);
                if (id == (output ? prefs.WaveOutput : prefs.WaveApp)) list.SelectedItem = item;
            };
            try
            {
                if (output)
                {
                    add("", "Follow default output");
                    Audio.Outputs((id, name, current) => add(id, name));
                }
                else Audio.Mixer((name, volume, set) => add(name, name));
            }
            catch (Exception) { sources.Children.Add(Text("Audio unavailable. Reconnect and refresh.", 12, Dim)); }
            list.SelectionChanged += delegate {
                var item = list.SelectedItem as ComboBoxItem;
                if (item == null) return;
                if (output) prefs.WaveOutput = (string)item.Tag; else prefs.WaveApp = (string)item.Tag;
                SavePrefs();
            };
            sources.Children.Add(list);
            sources.Children.Add(Btn("Refresh sources", refresh));
        };
        Choices(content, new[] { "Player", "App", "Output" }, new[] { "player", "app", "output" },
            () => prefs.WaveSource, v => { prefs.WaveSource = v; SavePrefs(); refresh(); });
        content.Children.Add(sources);
        refresh();
        var options = new UniformGrid { Columns = 2, Margin = new Thickness(0, 10, 0, 0) };
        Toggle(options, "Enabled", "Stop or start analysis", () => prefs.WaveEnabled, v => { prefs.WaveEnabled = v; SavePrefs(); });
        Toggle(options, "In the pill", "Show compact bars", () => prefs.WavePill, v => { prefs.WavePill = v; SavePrefs(); });
        Toggle(options, "While paused", "App or output activity", () => prefs.WaveIdle, v => { prefs.WaveIdle = v; SavePrefs(); });
        Toggle(options, "Smooth fall", "Slow the return to zero", () => prefs.WaveSmooth, v => { prefs.WaveSmooth = v; SavePrefs(); });
        Toggle(options, "Rounded bars", "Soften the ends", () => prefs.WaveRound, v => { prefs.WaveRound = v; redraw(); SavePrefs(); });
        Toggle(options, "Accent colour", "Off uses white", () => prefs.WaveAccent, v => { prefs.WaveAccent = v; redraw(); SavePrefs(); });
        content.Children.Add(options);
        Slider(content, "Sensitivity", 10, 500, 5, () => prefs.WaveGain, v => prefs.WaveGain = v, v => v + "%", null);
        Slider(content, "Noise threshold", 0, 30, 1, () => prefs.WaveGate, v => prefs.WaveGate = v, v => v + "%", null);
        Slider(content, "Fall speed", 5, 100, 5, () => prefs.WaveDecay, v => prefs.WaveDecay = v, v => v + "%", null);
        Slider(content, "Bars", 4, 16, 1, () => prefs.WaveCount, v => prefs.WaveCount = v, v => v.ToString(), redraw);
        Slider(content, "Pill bar height", 6, 28, 1, () => prefs.WaveHeight, v => prefs.WaveHeight = v, v => v + " px", redraw);
        waveWindow.Show();
    }
}
