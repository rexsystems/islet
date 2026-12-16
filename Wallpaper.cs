using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows.Controls;
using System.Windows.Media.Imaging;

partial class Islet
{
    [ComImport, Guid("C2CF3110-460E-4FC1-B9D0-8A1C0C9CC4BD")] class DesktopWallpaper { }
    [ComImport, Guid("B92B56A9-8B55-4E14-9A89-0199BBB6F93B"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IDesktopWallpaper
    {
        void SetWallpaper([MarshalAs(UnmanagedType.LPWStr)] string monitor, [MarshalAs(UnmanagedType.LPWStr)] string file);
        void GetWallpaper(); void GetMonitorDevicePathAt(); void GetMonitorDevicePathCount(); void GetMonitorRECT();
        void SetBackgroundColor(); void GetBackgroundColor(); void SetPosition(); void GetPosition();
        void SetSlideshow(IntPtr items);
        void GetSlideshow();
        void SetSlideshowOptions(uint options, uint milliseconds);
        void GetSlideshowOptions();
        void AdvanceSlideshow(IntPtr monitor, int direction);
        int GetStatus();
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode, ExactSpelling = true, PreserveSig = false)]
    static extern void SHCreateItemFromParsingName(string path, IntPtr context, ref Guid iid, out IntPtr item);
    [DllImport("shell32.dll", PreserveSig = false)]
    static extern void SHCreateShellItemArrayFromShellItem(IntPtr item, ref Guid iid, out IntPtr array);

    class DialogOwner : System.Windows.Forms.IWin32Window { public IntPtr Handle { get; set; } }
    bool dialogOpen;
    byte[] wallpaperCover;
    static string DataFile(string name) { return Path.Combine(Path.GetDirectoryName(PrefsFile), name); }

    void ChangeWallpaper(Action<IDesktopWallpaper> change)
    {
        try
        {
            var desktop = (IDesktopWallpaper)new DesktopWallpaper();
            try { change(desktop); }
            finally { Marshal.ReleaseComObject(desktop); }
        }
        catch (Exception ex) { Notice("Wallpaper unchanged. " + ex.Message); }
    }

    void UseCover(IDesktopWallpaper desktop)
    {
        if (wallpaperCover == null) { Notice("Play a track with album art first."); return; }
        Directory.CreateDirectory(Path.GetDirectoryName(PrefsFile));
        var file = DataFile("album-cover.png");
        using (var stream = new MemoryStream(wallpaperCover))
        {
            var encoder = new PngBitmapEncoder();
            encoder.Frames.Add(BitmapFrame.Create(stream, BitmapCreateOptions.None, BitmapCacheOption.OnLoad));
            using (var output = File.Create(file)) encoder.Save(output);
        }
        desktop.SetWallpaper(null, file);
        Notice("Album cover applied to all screens.");
    }

    static void Slideshow(IDesktopWallpaper desktop, string folder, int minutes)
    {
        var itemId = new Guid("43826D1E-E718-42EE-BC55-A1E261C37BFE");
        var arrayId = new Guid("B63EA76D-1F85-456F-A19C-48159EFA858B");
        IntPtr item = IntPtr.Zero, array = IntPtr.Zero;
        try
        {
            SHCreateItemFromParsingName(folder, IntPtr.Zero, ref itemId, out item);
            SHCreateShellItemArrayFromShellItem(item, ref arrayId, out array);
            desktop.SetSlideshow(array);
            desktop.SetSlideshowOptions(0, (uint)minutes * 60000);
        }
        finally
        {
            if (array != IntPtr.Zero) Marshal.Release(array);
            if (item != IntPtr.Zero) Marshal.Release(item);
        }
    }

    void ChooseSlideshow()
    {
        dialogOpen = true;
        try
        {
            using (var picker = new System.Windows.Forms.FolderBrowserDialog { Description = "Choose pictures for the desktop slideshow" })
            {
                if (picker.ShowDialog(new DialogOwner { Handle = new System.Windows.Interop.WindowInteropHelper(settingsWindow ?? this).Handle }) != System.Windows.Forms.DialogResult.OK) return;
                ChangeWallpaper(d => {
                    Slideshow(d, picker.SelectedPath, prefs.SlideMinutes);
                    Notice("Slideshow started. " + picker.SelectedPath);
                });
            }
        }
        finally { dialogOpen = false; holdUntil = DateTime.Now.AddSeconds(5); }
    }

    void StepWallpaper(int direction)
    {
        ChangeWallpaper(d => {
            int status = d.GetStatus();
            if ((status & 2) == 0) { Notice("Choose a slideshow folder first."); return; }
            if ((status & 4) != 0 || (status & 1) == 0) { Notice("Windows has paused the slideshow."); return; }
            d.AdvanceSlideshow(IntPtr.Zero, direction);
            Notice("Desktop picture changed.");
        });
    }

    void BuildWallpaper(Panel panel)
    {
        Section(panel, "Wallpaper", "Previous and Next use the Windows slideshow. Album art replaces it on all screens.");
        Actions(panel, "Previous", () => StepWallpaper(1), "Next", () => StepWallpaper(0),
            "Album art", () => ChangeWallpaper(UseCover));
        Slider(panel, "Slideshow interval", 1, 60, 1, () => prefs.SlideMinutes, v => prefs.SlideMinutes = v, v => v + " min", null);
        panel.Children.Add(Btn("Choose folder and start slideshow", ChooseSlideshow));
    }
}
