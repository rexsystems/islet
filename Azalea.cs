using System;
using System.ComponentModel;
using System.Diagnostics;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using System.Threading.Tasks;

// Connects through Azalea itself: brings it forward, opens its Ctrl+/ menu, picks the server.
partial class Islet
{
    [StructLayout(LayoutKind.Explicit, Size = 40)]
    struct KeyInput
    {
        [FieldOffset(0)] public uint Type;
        [FieldOffset(8)] public ushort Key;
        [FieldOffset(10)] public ushort Scan;
        [FieldOffset(12)] public uint Flags;
    }

    [DllImport("user32.dll")] static extern uint SendInput(uint count, KeyInput[] inputs, int size);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern short VkKeyScan(char c);
    [DllImport("user32.dll")] static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr h, out uint process);
    [DllImport("user32.dll")] static extern bool IsIconic(IntPtr h);
    [DllImport("user32.dll")] static extern bool ShowWindow(IntPtr h, int command);

    [DllImport("user32.dll")] static extern uint MapVirtualKey(uint code, uint kind);
    [DllImport("user32.dll")] static extern bool GetClientRect(IntPtr h, out Edges r);
    [DllImport("user32.dll")] static extern bool PostMessage(IntPtr h, int message, IntPtr wparam, IntPtr lparam);

    bool connecting;

    // Azalea ignores its own shortcuts until something in the window has the keyboard. A click on the
    // empty left margin gives it that; it is posted to the window, so the mouse pointer does not move.
    static void Wake(IntPtr window)
    {
        Edges area;
        if (!GetClientRect(window, out area)) return;
        var spot = (IntPtr)(((area.Bottom / 2) << 16) | 60);
        PostMessage(window, 0x0200, IntPtr.Zero, spot);
        PostMessage(window, 0x0201, (IntPtr)1, spot);
        PostMessage(window, 0x0202, IntPtr.Zero, spot);
    }

    static void Press(ushort key, bool down)
    {
        var input = new[] { new KeyInput { Type = 1, Key = key, Scan = (ushort)MapVirtualKey(key, 0), Flags = down ? 0u : 2u } };
        SendInput(1, input, Marshal.SizeOf(typeof(KeyInput)));
    }

    static void TypeText(string text)
    {
        foreach (var c in text)
        {
            var pair = new[] { new KeyInput { Type = 1, Scan = c, Flags = 4 }, new KeyInput { Type = 1, Scan = c, Flags = 6 } };
            SendInput(2, pair, Marshal.SizeOf(typeof(KeyInput)));
        }
    }

    // Keys are only ever sent while Azalea is the window in front.
    static bool InFront(int processId)
    {
        uint owner;
        GetWindowThreadProcessId(GetForegroundWindow(), out owner);
        return owner == processId;
    }

    // What to type in Azalea's menu. The address goes first: should the text ever land in a terminal,
    // "user@host" is not a command, and only plain words of the name follow it.
    static string Query(Server host)
    {
        var plain = @"^[A-Za-z0-9._%:][A-Za-z0-9._%:\-]*$";
        if (!Regex.IsMatch(host.User ?? "", plain) || !Regex.IsMatch(host.Address ?? "", plain)) return null;
        var words = (host.Name ?? "").Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries)
            .Where(w => w.All(c => char.IsLetterOrDigit(c) || c == '-' || c == '_' || c == '.'));
        var address = host.User + "@" + host.Address + (host.Port == 22 ? "" : ":" + host.Port);
        return (address + " " + string.Join(" ", words)).Trim();
    }

    // Newer Azalea builds take "connect <id>" on their single-instance port and open the server
    // themselves. False when Azalea is not running or the id is not a plain one.
    static bool TellAzalea(Server host)
    {
        if (string.IsNullOrEmpty(host.Id) || !Regex.IsMatch(host.Id, @"^[A-Za-z0-9\-]{1,64}$")) return false;
        try
        {
            var file = System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
                "me.rexsystems.azalea.desktop", "instance.port");
            int port;
            if (!System.IO.File.Exists(file) || !int.TryParse(System.IO.File.ReadAllText(file).Trim(), out port)) return false;
            using (var client = new System.Net.Sockets.TcpClient())
            {
                if (!client.ConnectAsync("127.0.0.1", port).Wait(800)) return false;
                var stream = client.GetStream();
                stream.ReadTimeout = 800;
                var line = System.Text.Encoding.ASCII.GetBytes("connect " + host.Id + "\n");
                stream.Write(line, 0, line.Length);
                var hello = new byte[6];
                int read = 0;
                while (read < 6) { int n = stream.Read(hello, read, 6 - read); if (n <= 0) break; read += n; }
                return read == 6 && System.Text.Encoding.ASCII.GetString(hello) == "azalea";
            }
        }
        catch (Exception) { return false; }
    }

    async void ConnectVia(Server host)
    {
        if (TellAzalea(host)) { Expand(false); Say("Opening " + host.Name + " in Azalea."); return; }
        var query = Query(host);
        if (query == null) { Say("This server has unusual characters in its name or user, so it was not opened."); return; }
        if (connecting) return;
        connecting = true;
        try
        {
            Say("Opening Azalea");
            var running = Process.GetProcessesByName("azalea").Length > 0;
            // A second start only asks the running Azalea to show itself.
            Process.Start(AppPath("Azalea", "azalea.exe"));
            Process azaleaApp = null;
            for (int i = 0; i < 50 && azaleaApp == null; i++)
            {
                await Task.Delay(200);
                azaleaApp = Process.GetProcessesByName("azalea").FirstOrDefault(p => p.MainWindowHandle != IntPtr.Zero);
            }
            if (azaleaApp == null) { Say("Azalea did not open a window."); return; }
            if (!running) await Task.Delay(2500); // a fresh start needs a moment to load the server list

            var window = azaleaApp.MainWindowHandle;
            if (IsIconic(window)) ShowWindow(window, 9);
            SetForegroundWindow(window);
            await Task.Delay(400);
            if (!InFront(azaleaApp.Id)) { Say("Windows did not bring Azalea to the front. Click the server again."); return; }
            Expand(false);
            Wake(window);
            await Task.Delay(350);

            var slash = VkKeyScan('/');
            bool shift = (slash & 0x100) != 0;
            Press(0x11, true); if (shift) Press(0x10, true);
            Press((ushort)(slash & 0xFF), true); Press((ushort)(slash & 0xFF), false);
            if (shift) Press(0x10, false); Press(0x11, false);
            await Task.Delay(350);
            if (!InFront(azaleaApp.Id)) return;
            TypeText(query);
            await Task.Delay(450);
            if (!InFront(azaleaApp.Id)) return;
            Press(0x0D, true); Press(0x0D, false);
            Say("Connecting in Azalea.");
        }
        catch (Win32Exception) { Say("Windows could not start Azalea."); }
        finally { connecting = false; }
    }
}
