using System;
using System.IO;
using System.Windows;
using System.Windows.Controls;

class Smoke
{
    [STAThread]
    static int Main()
    {
        try
        {
            Islet.CheckWindows();
            Console.WriteLine("Passed");
            return 0;
        }
        catch (Exception ex) { Console.Error.WriteLine(ex); return 1; }
    }
}

partial class Islet
{
    public static void CheckWindows()
    {
        var options = new Prefs { Scale = 999, WaveCount = -1 };
        options.Clamp();
        if (options.Scale != 150 || options.WaveCount != 4) throw new Exception("Invalid preferences");
        foreach (var key in ProfileFields)
            if (typeof(Prefs).GetField(key) == null) throw new Exception(key);
        if (CentreOn(10, 300, 0, 900) != 0 || CentreOn(-10, 300, -900, 0) != -300)
            throw new Exception("Screen edges");
        foreach (double scale in new[] { .5, 1, 1.25, 1.5, 2.25 })
        {
            var glass = new Glass((int)(600 * scale), (int)(680 * scale), scale);
            glass.Draw(170, 8, 260, 40, 20);
            glass.Draw(8, 110, 540, 460, 28);
            var pixel = new int[1];
            glass.Surface.CopyPixels(new Int32Rect((int)(275 * scale), (int)(220 * scale), 1, 1), pixel, 4, 0);
            if ((pixel[0] >> 24) != -1) throw new Exception("Glass centre");
        }
        Console.WriteLine("Glass / positioning / profile fields OK");
        CheckFullscreen();
        Console.WriteLine("Fullscreen detection OK");
        const string sums = "e3b0c44298fc1c149afbf4c8996fb92427ae41e4649b934ca495991b7852b855  test.zip\n";
        Updater.Verify(new byte[0], sums, "test.zip");
        try { Updater.Verify(new byte[1], sums, "test.zip"); throw new Exception("Bad checksum accepted"); }
        catch (InvalidDataException) { }
        Console.WriteLine("Checksums OK");
        var samples = new float[2048];
        var window = new double[2048];
        var bands = new float[4];
        for (int i = 0; i < samples.Length; i++)
        {
            window[i] = 0.5 - 0.5 * Math.Cos(2 * Math.PI * i / samples.Length);
            samples[i] = (float)Math.Sin(2 * Math.PI * 4 * i / samples.Length);
        }
        Spectrum.Analyse(samples, new double[2048], new double[2048], window, 48000, bands);
        for (int i = 0; i < samples.Length; i++) samples[i] = -samples[i];
        Spectrum.Analyse(samples, new double[2048], new double[2048], window, 48000, bands);
        if (bands[0] < .6 || bands[3] > .01) throw new Exception("Bass detection");
        var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        var island = new Islet();
        island.BuildSettings();
        island.BuildWidgetBody();
        island.ApplyWidgetLook();
        island.BuildDevices(island.devicesPage);
        island.prefs.WaveEnabled = true;
        island.prefs.WaveSource = "app";
        island.prefs.WaveApp = "__missing_audio_session__";
        island.prefs.WaveDecay = 5;
        island.preview = new StackPanel();
        island.MakeBars(island.preview, true);
        island.lastSource = "output|previous";
        island.historyLevels[15] = 1;
        foreach (var panel in new[] { island.bars, island.preview })
            foreach (System.Windows.Shapes.Rectangle bar in panel.Children) bar.Height = 14;
        island.UpdateWave();
        foreach (var panel in new[] { island.bars, island.preview })
            foreach (System.Windows.Shapes.Rectangle bar in panel.Children)
                if (bar.Height != 2) throw new Exception("Stale waveform");
        if (island.spectrum.Want || Array.Exists(island.historyLevels, n => n != 0)) throw new Exception("Output mix fallback");
        island.preview = null;
        Console.WriteLine("Waveform isolation OK");
        island.ShowPage(island.settingsPage);
        island.body.Visibility = Visibility.Visible;
        island.body.MaxHeight = 440;
        island.body.Measure(new Size(540, double.PositiveInfinity));
        island.body.Arrange(new Rect(0, 0, 540, island.body.DesiredSize.Height));
        if (island.body.DesiredSize.Height > 440) throw new Exception("Unbounded settings");
        Console.WriteLine("Settings and widget UI OK");
        if (Environment.GetEnvironmentVariable("ISLET_NATIVE_TEST") == "1")
        {
            island.OpenSettingsWindow();
            island.OpenWaveform();
            island.waveWindow.UpdateLayout();
            island.settingsWindow.UpdateLayout();
            island.UpdateWave();
            island.waveWindow.Close();
            island.settingsWindow.Close();
            if (island.settingsPage.Parent == null) throw new Exception("Settings not reattached");
            Console.WriteLine("Tray windows OK");
            Console.WriteLine("Taskbar auto-hide: " + AutoHide());
            var desktop = (IDesktopWallpaper)new DesktopWallpaper();
            Console.WriteLine("Wallpaper status: " + desktop.GetStatus());
            int outputs = 0, sessions = 0, meters = 0;
            Audio.Outputs((id, name, current) => { if (string.IsNullOrEmpty(name)) throw new Exception("No name"); outputs++; });
            if (outputs > 0) Audio.Mixer((name, value, change) => { Audio.AppPeak(name); sessions++; if (Audio.HasMeter(name)) meters++; });
            Console.WriteLine("Audio outputs: " + outputs + ", app groups: " + sessions + ", meters: " + meters);
            if (sessions > 0 && meters == 0) throw new Exception("No per-app meter");
        }
        app.Shutdown();
    }

    static Seen Win(int left, int top, int right, int bottom, int style, int extra, bool zoomed = false, bool front = false)
    {
        var box = System.Drawing.Rectangle.FromLTRB(left, top, right, bottom);
        return new Seen { Frame = box, Client = box, Style = style, Extra = extra, Zoomed = zoomed, Front = front };
    }

    static void CheckFullscreen()
    {
        var main = new System.Drawing.Rectangle(0, 0, 1920, 1080);
        var work = new System.Drawing.Rectangle(0, 0, 1920, 1032);
        var game = Win(0, 0, 1920, 1080, 0x14000000, 0);
        var chat = Win(-1928, 148, 8, 1196, 0x15CF0000, 0x240100, true, true); // maximised on the other monitor, with focus
        var browser = Win(-8, -8, 1928, 1040, 0x17CF0000, 0x100, true);
        var overlay = Win(0, 0, 1920, 1080, unchecked((int)0x94000000), 0x08080080);
        Expect(true, "game", main, work, game, browser);
        Expect(true, "game, focus on the other monitor", main, work, chat, game, browser);
        Expect(true, "game under a small always-on-top window", main, work, Win(100, 100, 600, 500, 0x14CF0000, 0x8), game);
        Expect(true, "borderless game that keeps its frame", main, work, Win(0, 0, 1920, 1080, 0x14CF0000, 0), browser);
        Expect(false, "browser over the game", main, work, browser, game);
        Expect(false, "driver overlay over the desktop", main, work, overlay, browser);
        Expect(false, "maximised with an auto-hiding taskbar", main, main, Win(0, 0, 1920, 1080, 0x17CF0000, 0x100, true), game);
        Expect(true, "film in a browser with an auto-hiding taskbar", main, main, Win(0, 0, 1920, 1080, 0x17000000, 0x100, true));
        Expect(false, "empty desktop", main, work);
    }

    static void Expect(bool wanted, string what, System.Drawing.Rectangle screen, System.Drawing.Rectangle work, params Seen[] stack)
    {
        if (CoveredByGame(stack, screen, work) != wanted) throw new Exception("Fullscreen: " + what);
    }
}
