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
        const string sums = "e3b0c44298fc1c149afbf4c8996fb92427ae41e4649b934ca495991b7852b855  test.zip\n";
        Updater.Verify(new byte[0], sums, "test.zip");
        try { Updater.Verify(new byte[1], sums, "test.zip"); throw new Exception("Bad checksum accepted"); }
        catch (InvalidDataException) { }
        Console.WriteLine("Checksums OK");
        var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        var island = new Islet();
        island.BuildSettings();
        island.BuildWidgetBody();
        island.ApplyWidgetLook();
        island.BuildDevices(island.devicesPage);
        island.UpdateWave();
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
}
