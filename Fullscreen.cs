using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows.Media.Animation;
using System.Windows.Threading;

// Decides when Islet steps aside: a game or film covers its monitor, nothing plays, or it was hidden from the tray.
partial class Islet
{
    delegate bool EachWindow(IntPtr h, IntPtr data);
    [DllImport("user32.dll")] static extern bool EnumWindows(EachWindow each, IntPtr data);
    [DllImport("user32.dll")] static extern bool IsWindowVisible(IntPtr h);
    [DllImport("user32.dll")] static extern bool IsWindow(IntPtr h);
    [DllImport("user32.dll")] static extern bool IsIconic(IntPtr h);
    [DllImport("user32.dll")] static extern bool IsZoomed(IntPtr h);
    [DllImport("user32.dll")] static extern IntPtr GetWindow(IntPtr h, uint relation);
    [DllImport("user32.dll")] static extern bool GetClientRect(IntPtr h, out Edges r);
    [DllImport("user32.dll")] static extern bool ClientToScreen(IntPtr h, ref Spot p);
    [DllImport("user32.dll")] static extern bool GetLayeredWindowAttributes(IntPtr h, out uint key, out byte alpha, out uint flags);
    [DllImport("dwmapi.dll")] static extern int DwmGetWindowAttribute(IntPtr h, int attribute, out int value, int size);

    struct Seen
    {
        public Rectangle Frame, Client;
        public int Style, Extra;
        public bool Zoomed, Owned, Front, Shell; // Owned: a dialog of a visible window. Some main windows have a hidden owner.
    }

    static bool Covers(Rectangle window, Rectangle screen)
    {
        // Some games and drivers leave the last pixel row free.
        return window.Left <= screen.Left + 2 && window.Top <= screen.Top + 2 && window.Right >= screen.Right - 2 && window.Bottom >= screen.Bottom - 2;
    }

    // Walks the windows from the top and answers for the first real one on that monitor. Focus does not matter:
    // a borderless game still fills its monitor while you type on the other one or open Start.
    static bool CoveredByGame(IEnumerable<Seen> stack, Rectangle screen, Rectangle work)
    {
        foreach (var w in stack)
        {
            if (w.Shell) continue;
            // Click-through, tool and never-focused windows are overlays, unless one has been opened and holds focus.
            if ((w.Extra & 0x080000A0) != 0 && !w.Front) continue;
            if (Covers(w.Client, screen))
                // With an auto-hiding taskbar an ordinary maximised window fills the monitor too.
                return !(w.Zoomed && (w.Style & 0x00040000) != 0 && work == screen);
            if ((w.Extra & 0x8) != 0 || w.Owned || w.Frame.Width < 200 || w.Frame.Height < 120) continue;
            if (screen.Contains(w.Frame.Left + w.Frame.Width / 2, w.Frame.Top + w.Frame.Height / 2)) return false;
        }
        return false;
    }

    static readonly HashSet<string> ShellClasses = new HashSet<string> {
        "Progman", "WorkerW", "Shell_TrayWnd", "Shell_SecondaryTrayWnd", "XamlExplorerHostIslandWindow",
        "Windows.UI.Core.CoreWindow", "TopLevelWindowForOverflowXamlIsland", "ForegroundStaging", "MultitaskingViewFrame" };
    static readonly HashSet<string> ShellPrograms = new HashSet<string>(StringComparer.OrdinalIgnoreCase) {
        "SnippingTool", "ScreenClippingHost", "LockApp", "LogonUI", "StartMenuExperienceHost", "SearchHost", "ShellExperienceHost", "ShellHost" };

    static List<Seen> WindowStack(Rectangle screen)
    {
        var stack = new List<Seen>();
        var front = GetForegroundWindow();
        uint self = (uint)Process.GetCurrentProcess().Id;
        EnumWindows((h, data) =>
        {
            Edges frame, inner;
            uint process;
            if (!IsWindowVisible(h) || IsIconic(h) || !GetWindowRect(h, out frame)) return true;
            GetWindowThreadProcessId(h, out process);
            if (process == self) return true;
            int cloaked;
            if (DwmGetWindowAttribute(h, 14, out cloaked, 4) == 0 && cloaked != 0) return true; // other virtual desktops, suspended apps
            var corner = new Spot();
            if (!GetClientRect(h, out inner) || !ClientToScreen(h, ref corner)) return true;
            var w = new Seen
            {
                Frame = Rectangle.FromLTRB(frame.Left, frame.Top, frame.Right, frame.Bottom),
                Client = new Rectangle(corner.X, corner.Y, inner.Right, inner.Bottom),
                Style = GetWindowLong(h, -16), Extra = GetWindowLong(h, -20),
                Zoomed = IsZoomed(h), Owned = IsWindowVisible(GetWindow(h, 4)), Front = h == front
            };
            uint key, flags; byte alpha;
            bool clear = (w.Extra & 0x80000) != 0 && GetLayeredWindowAttributes(h, out key, out alpha, out flags) && (flags & 2) != 0 && alpha == 0;
            var name = new StringBuilder(64);
            GetClassName(h, name, name.Capacity);
            w.Shell = clear || ShellClasses.Contains(name.ToString()) || (Covers(w.Client, screen) && ShellPrograms.Contains(ProgramOf(process)));
            stack.Add(w);
            return true;
        }, IntPtr.Zero);
        return stack;
    }

    static uint namedProcess;
    static string namedProgram = "";

    // A game stays in front for hours, so its name is looked up once.
    static string ProgramOf(uint process)
    {
        if (process == namedProcess) return namedProgram;
        string name = "";
        try { using (var p = Process.GetProcessById((int)process)) name = p.ProcessName; }
        catch (ArgumentException) { }
        catch (InvalidOperationException) { }
        catch (System.ComponentModel.Win32Exception) { }
        namedProcess = process; namedProgram = name;
        return name;
    }

    bool gameOver, away, barLost;
    DateTime lastGame, closedAt;

    void WatchFullscreen()
    {
        var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(200) };
        timer.Tick += delegate
        {
            var now = DateTime.UtcNow;
            if (prefs.HideFullscreen)
            {
                var screen = TargetScreen();
                if (CoveredByGame(WindowStack(screen.Bounds), screen.Bounds, screen.WorkingArea)) { gameOver = true; lastGame = now; }
                // Games drop and rebuild their window while loading, so wait before coming back.
                else if (now - lastGame > TimeSpan.FromMilliseconds(700)) gameOver = false;
            }
            else gameOver = false;
            if (widget != null && !IsWindow(widgetOwner)) EnsureWidget();
            HideForFullscreen();
        };
        timer.Start();
    }

    void HideForFullscreen()
    {
        if (!IsLoaded) return;
        bool idle = prefs.HideIdle && title.Text == "Nothing is playing" && timerEnd == null && banner == None;
        bool hide = !expanded && (silenced || barLost || idle || gameOver);
        if (hide == away) return;
        if (hide && DateTime.UtcNow - closedAt < TimeSpan.FromMilliseconds(450)) return; // finish the closing animation first
        away = hide;
        glass.Paused = hide;
        // Really hidden, not just transparent: a window left over a borderless game costs it frames.
        if (hide)
        {
            Hide();
            if (widget != null) widget.Hide();
            return;
        }
        if (widget != null) Appear(widget);
        Appear(this);
    }

    static void Appear(System.Windows.Window window)
    {
        window.BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(180)) { FillBehavior = FillBehavior.Stop });
        window.Show();
    }
}
