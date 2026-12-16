using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using Microsoft.Win32;

// Windows settings for the current user.
partial class Islet
{
    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    static extern IntPtr SendMessageTimeout(IntPtr h, uint message, IntPtr wparam, string lparam, uint flags, uint timeout, out IntPtr result);
    [DllImport("shell32.dll")] static extern void SHChangeNotify(int eventId, uint flags, IntPtr a, IntPtr b);

    const string Personalize = @"Themes\Personalize", Advanced = @"Explorer\Advanced";
    const string ClassicMenuKey = @"Software\Classes\CLSID\{86ca1aa0-34aa-4e8b-a509-50c905bae2a2}";

    static void SetExplorer(string key, string name, int value)
    {
        try
        {
            using (var k = Registry.CurrentUser.CreateSubKey(@"Software\Microsoft\Windows\CurrentVersion\" + key))
                k.SetValue(name, value, RegistryValueKind.DWord);
        }
        catch (UnauthorizedAccessException) { }
        catch (System.Security.SecurityException) { }
        catch (IOException) { }
    }

    // Tells running programs, Explorer included, that a setting moved so they redraw without a restart.
    static void Announce(string area)
    {
        IntPtr ignored;
        SendMessageTimeout((IntPtr)0xFFFF, 0x1A, IntPtr.Zero, area, 0x2, 300, out ignored);
        SHChangeNotify(0x08000000, 0, IntPtr.Zero, IntPtr.Zero);
    }

    void Flag(Panel into, string label, string hint, string key, string name, int on, int off, int fallback)
    {
        Toggle(into, label, hint, () => ExplorerSetting(key, name, fallback) == on, v =>
        {
            SetExplorer(key, name, v ? on : off);
            Announce(key == Personalize ? "ImmersiveColorSet" : "TraySettings");
        });
    }

    static bool ClassicMenu()
    {
        try { using (var k = Registry.CurrentUser.OpenSubKey(ClassicMenuKey + @"\InprocServer32")) return k != null; }
        catch (System.Security.SecurityException) { return false; }
    }

    // An empty InprocServer32 for this class is the known switch back to the full right-click menu on Windows 11.
    void SetClassicMenu(bool on)
    {
        try
        {
            if (on) using (var k = Registry.CurrentUser.CreateSubKey(ClassicMenuKey + @"\InprocServer32")) k.SetValue("", "");
            else Registry.CurrentUser.DeleteSubKeyTree(ClassicMenuKey, false);
            settingsNote.Text = "Sign out and back in, or restart Explorer, for the right-click menu to change.";
            Refit();
        }
        catch (UnauthorizedAccessException) { settingsNote.Text = "Windows would not let Islet change that."; }
        catch (System.Security.SecurityException) { settingsNote.Text = "Windows would not let Islet change that."; }
    }

    void BuildTweaks(Panel into)
    {
        Toggle(into, "Auto-hide taskbar", "Reveal it at the screen edge", () => AutoHide(), v => { AutoHide(v); EnsureWidget(); });
        BuildWallpaper(into);
        Section(into, "Colours", "Dark or light for apps and Windows together.");
        Choices(into, new[] { "Dark", "Light" }, new[] { "dark", "light" },
            () => ExplorerSetting(Personalize, "AppsUseLightTheme", 0) == 1 ? "light" : "dark",
            v =>
            {
                int light = v == "light" ? 1 : 0;
                SetExplorer(Personalize, "AppsUseLightTheme", light);
                SetExplorer(Personalize, "SystemUsesLightTheme", light);
                Announce("ImmersiveColorSet");
            });

        Section(into, "Taskbar icons", null);
        if (Windows11)
            Choices(into, new[] { "Left", "Centre" }, new[] { "left", "center" },
                () => ExplorerSetting(Advanced, "TaskbarAl", 1) == 0 ? "left" : "center",
                v => { SetExplorer(Advanced, "TaskbarAl", v == "left" ? 0 : 1); Announce("TraySettings"); });
        Choices(into, new[] { "No search", "Search icon", "Search box" }, new[] { "0", "1", "2" },
            () => ExplorerSetting("Search", "SearchboxTaskbarMode", 1).ToString(),
            v => { SetExplorer("Search", "SearchboxTaskbarMode", int.Parse(v)); Announce("TraySettings"); });

        var grid = new UniformGrid { Columns = 2, Margin = new Thickness(0, 6, 0, 0) };
        Flag(grid, "File extensions", "Show .mp3, .png and so on", Advanced, "HideFileExt", 0, 1, 1);
        Flag(grid, "Hidden files", "Show them in folders", Advanced, "Hidden", 1, 2, 2);
        Flag(grid, "Clock seconds", "In the taskbar clock", Advanced, "ShowSecondsInSystemClock", 1, 0, 0);
        Flag(grid, "Desktop icons", "Show them on the desktop", Advanced, "HideIcons", 0, 1, 0);
        Flag(grid, "Task view button", "On the taskbar", Advanced, "ShowTaskViewButton", 1, 0, 1);
        if (Windows11)
        {
            Flag(grid, "Widgets button", "On the taskbar", Advanced, "TaskbarDa", 1, 0, 1);
            Flag(grid, "Snap layouts", "When over maximise", Advanced, "EnableSnapAssistFlyout", 1, 0, 1);
            Flag(grid, "Compact folders", "Tighter rows in Explorer", Advanced, "UseCompactMode", 1, 0, 0);
        }
        Flag(grid, "Transparency", "Glass in Windows and apps", Personalize, "EnableTransparency", 1, 0, 1);
        Flag(grid, "Accent on taskbar", "Colour Start and taskbar", Personalize, "ColorPrevalence", 1, 0, 0);
        Flag(grid, "Full path in title", "In Explorer windows", @"Explorer\CabinetState", "FullPath", 1, 0, 0);
        if (Windows11) Toggle(grid, "Classic right-click", "The full menu, no Show more", ClassicMenu, SetClassicMenu);
        into.Children.Add(grid);
    }
}
