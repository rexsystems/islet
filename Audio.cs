using System;
using System.Collections.Generic;
using System.Windows.Controls;
using System.Runtime.InteropServices;

// Reads the default output device: master volume, mute and the current loudness. It never records audio.
public class Audio
{
    [ComImport, Guid("BCDE0395-E52F-467C-8E3D-C4579291692E")] class Enumerator { }

    [Guid("A95664D2-9614-4F35-A746-DE8DB63617E6"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IMMDeviceEnumerator
    {
        [PreserveSig] int EnumAudioEndpoints(int flow, int mask, out IDevices devices);
        [PreserveSig] int GetDefaultAudioEndpoint(int flow, int role, out IMMDevice device);
    }

    [Guid("D666063F-1587-4E43-81F1-B948E807363F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IMMDevice
    {
        [PreserveSig] int Activate(ref Guid iid, int context, IntPtr parameters, [MarshalAs(UnmanagedType.IUnknown)] out object result);
        IProperties OpenPropertyStore(int access);
        [return: MarshalAs(UnmanagedType.LPWStr)] string GetId();
    }

    // Method order matters for COM; the unused ones only hold their slots.
    [Guid("5CDF2C82-841E-4546-9722-0CF74078229A"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IAudioEndpointVolume
    {
        [PreserveSig] int RegisterControlChangeNotify(IntPtr notify);
        [PreserveSig] int UnregisterControlChangeNotify(IntPtr notify);
        [PreserveSig] int GetChannelCount(out int count);
        [PreserveSig] int SetMasterVolumeLevel(float level, ref Guid context);
        [PreserveSig] int SetMasterVolumeLevelScalar(float level, ref Guid context);
        [PreserveSig] int GetMasterVolumeLevel(out float level);
        [PreserveSig] int GetMasterVolumeLevelScalar(out float level);
        [PreserveSig] int SetChannelVolumeLevel(uint channel, float level, ref Guid context);
        [PreserveSig] int SetChannelVolumeLevelScalar(uint channel, float level, ref Guid context);
        [PreserveSig] int GetChannelVolumeLevel(uint channel, out float level);
        [PreserveSig] int GetChannelVolumeLevelScalar(uint channel, out float level);
        [PreserveSig] int SetMute(int mute, ref Guid context);
        [PreserveSig] int GetMute(out int mute);
    }

    [Guid("C02216F6-8C67-4B5B-9D00-D008E73E0064"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IAudioMeterInformation
    {
        [PreserveSig] int GetPeakValue(out float peak);
    }

    IAudioEndpointVolume volume;
    IAudioMeterInformation meter;
    DateTime opened, failed;

    // Reopened every few seconds so that switching speakers or headphones is picked up.
    bool Open()
    {
        var now = DateTime.Now;
        if (volume != null && now - opened < TimeSpan.FromSeconds(3)) return true;
        if (now - failed < TimeSpan.FromSeconds(2)) return false;
        volume = null; meter = null;
        try
        {
            IMMDevice device;
            if (((IMMDeviceEnumerator)new Enumerator()).GetDefaultAudioEndpoint(0, 1, out device) == 0)
            {
                var volumeId = typeof(IAudioEndpointVolume).GUID;
                var meterId = typeof(IAudioMeterInformation).GUID;
                object first, second;
                if (device.Activate(ref volumeId, 23, IntPtr.Zero, out first) == 0 && device.Activate(ref meterId, 23, IntPtr.Zero, out second) == 0)
                {
                    volume = (IAudioEndpointVolume)first;
                    meter = (IAudioMeterInformation)second;
                    opened = now;
                    return true;
                }
            }
        }
        // A device that is being switched or unplugged can fail the interface cast with
        // InvalidCastException instead of a COMException. Either way, try again in a moment.
        catch (Exception) { volume = null; meter = null; }
        failed = now;
        return false;
    }

    public bool TryVolume(out float level, out bool muted)
    {
        level = 0; muted = false;
        try
        {
            int flag;
            if (Open() && volume.GetMasterVolumeLevelScalar(out level) == 0 && volume.GetMute(out flag) == 0)
            {
                muted = flag != 0;
                return true;
            }
        }
        catch (Exception) { }
        volume = null;
        return false;
    }

    public float Peak()
    {
        try
        {
            float peak;
            if (Open() && meter.GetPeakValue(out peak) == 0) return peak;
        }
        catch (Exception) { volume = null; meter = null; }
        return 0;
    }
    [ComImport, Guid("0BD7A1BE-7A1A-44DB-8397-CC5392387B5E"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IDevices { int GetCount(); IMMDevice Item(int index); }

    [StructLayout(LayoutKind.Sequential)] struct Key { public Guid Format; public int Id; }
    [StructLayout(LayoutKind.Explicit, Size = 24)]
    struct Variant { [FieldOffset(0)] public ushort Type; [FieldOffset(8)] public IntPtr Text; }
    [DllImport("ole32.dll")] static extern int PropVariantClear(ref Variant value);
    [ComImport, Guid("886D8EEB-8CF2-4446-8D02-CDBA1DBDCF99"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IProperties { void Count(); void At(); void GetValue(ref Key key, out Variant value); }

    [ComImport, Guid("870AF99C-171D-4F9E-AF0D-E63DF40C2BC9")] class Policy { }
    [ComImport, Guid("F8679F50-850A-41CF-9C72-430F290290C8"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IPolicyConfig
    {
        void Mix(); void Format(); void Reset(); void SetFormat(); void Period(); void SetPeriod();
        void Share(); void SetShare(); void Property(); void SetProperty();
        void SetDefaultEndpoint([MarshalAs(UnmanagedType.LPWStr)] string id, int role);
    }

    [ComImport, Guid("77AA99A0-1BD6-484F-8BC7-2C654C9A9B6F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface ISessionManager { void Control(); void Volume(); ISessions GetSessionEnumerator(); }
    [ComImport, Guid("E2F5BB11-0570-40CA-ACDD-3AA01277DEE8"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface ISessions { int Count(); [return: MarshalAs(UnmanagedType.IUnknown)] object GetSession(int index); }
    [ComImport, Guid("BFB7FF88-7239-4FC9-8FA2-07C950BE9C6D"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface ISession
    {
        int State(); void Name(); void SetName(); void Icon(); void SetIcon(); void Group(); void SetGroup();
        void Register(); void Unregister(); void Id(); void InstanceId(); int ProcessId();
    }
    [ComImport, Guid("87CE5498-68D6-44E5-9215-6DA47EF883D8"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface ISimpleVolume { void SetMasterVolume(float level, ref Guid context); float GetMasterVolume(); }

    public void SelectOutput(string id)
    {
        var policy = (IPolicyConfig)new Policy();
        for (int role = 0; role < 3; role++) policy.SetDefaultEndpoint(id, role);
        volume = null; meter = null; refreshMeters = DateTime.MinValue;
    }

    public static void Outputs(Action<string,string,bool> add)
    {
        var devices = (IMMDeviceEnumerator)new Enumerator();
        IMMDevice current;
        string active = devices.GetDefaultAudioEndpoint(0, 1, out current) == 0 ? current.GetId() : "";
        IDevices list;
        Marshal.ThrowExceptionForHR(devices.EnumAudioEndpoints(0, 1, out list));
        var key = new Key { Format = new Guid("A45C254E-DF1C-4EFD-8020-67D146A850E0"), Id = 14 };
        int count = list.GetCount();
        for (int i = 0; i < count; i++)
        {
            var device = list.Item(i);
            string id = device.GetId();
            Variant name;
            device.OpenPropertyStore(0).GetValue(ref key, out name);
            try { add(id, name.Type == 31 ? Marshal.PtrToStringUni(name.Text) : id, id == active); }
            finally { PropVariantClear(ref name); }
        }
    }

    static readonly Dictionary<string,List<IAudioMeterInformation>> meters = new Dictionary<string,List<IAudioMeterInformation>>(StringComparer.OrdinalIgnoreCase);
    static DateTime refreshMeters;
    static readonly Dictionary<string,string> appNames = new Dictionary<string,string>(StringComparer.OrdinalIgnoreCase);

    [DllImport("kernel32.dll")] static extern IntPtr OpenProcess(uint access, bool inherit, int pid);
    [DllImport("kernel32.dll")] static extern bool CloseHandle(IntPtr handle);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    static extern int GetApplicationUserModelId(IntPtr handle, ref int length, System.Text.StringBuilder id);

    // Packaged players report a media session ID which often differs from their process name.
    static void RememberPlayer(int pid, string name)
    {
        var handle = OpenProcess(0x1000, false, pid);
        if (handle == IntPtr.Zero) return;
        try
        {
            int length = 256;
            var id = new System.Text.StringBuilder(length);
            if (GetApplicationUserModelId(handle, ref length, id) == 0 && id.Length != 0)
                appNames[id.ToString()] = name;
        }
        finally { CloseHandle(handle); }
    }

    public static string PlayerName(string id)
    {
        string name;
        return appNames.TryGetValue(id, out name) ? name : null;
    }

    public static bool HasMeter(string name) { return meters.ContainsKey(name); }

    public static double AppPeak(string name)
    {
        if (string.IsNullOrEmpty(name)) return 0;
        try
        {
            if (DateTime.UtcNow >= refreshMeters)
            {
                refreshMeters = DateTime.UtcNow.AddSeconds(2);
                Mixer(null);
            }
            List<IAudioMeterInformation> sources;
            if (!meters.TryGetValue(name, out sources)) return 0;
            double peak = 0;
            foreach (var source in sources)
            {
                float value;
                if (source.GetPeakValue(out value) == 0 && !float.IsNaN(value)) peak = Math.Max(peak, value);
            }
            return peak;
        }
        catch (Exception) { return 0; }
    }

    public static void Mixer(Action<string,int,Action<int>> add)
    {
        meters.Clear();
        appNames.Clear();
        IMMDevice device;
        Marshal.ThrowExceptionForHR(((IMMDeviceEnumerator)new Enumerator()).GetDefaultAudioEndpoint(0, 1, out device));
        var iid = typeof(ISessionManager).GUID;
        object manager;
        Marshal.ThrowExceptionForHR(device.Activate(ref iid, 23, IntPtr.Zero, out manager));
        var sessions = ((ISessionManager)manager).GetSessionEnumerator();
        var groups = new SortedDictionary<string,List<ISimpleVolume>>(StringComparer.OrdinalIgnoreCase);
        int count = sessions.Count();
        for (int i = 0; i < count; i++)
        {
            try
            {
                var item = sessions.GetSession(i);
                var session = (ISession)item;
                if (session.State() == 2) continue;
                int pid = session.ProcessId();
                string name = "System sounds";
                if (pid != 0) using (var process = System.Diagnostics.Process.GetProcessById(pid)) name = process.ProcessName;
                var meter = item as IAudioMeterInformation;
                if (meter != null)
                {
                    if (pid != 0) RememberPlayer(pid, name);
                    if (!meters.ContainsKey(name)) meters[name] = new List<IAudioMeterInformation>();
                    meters[name].Add(meter);
                }
                if (add == null) continue;
                if (!groups.ContainsKey(name)) groups[name] = new List<ISimpleVolume>();
                groups[name].Add((ISimpleVolume)item);
            }
            catch (ArgumentException) { } // process already exited
            catch (InvalidOperationException) { }
            catch (System.ComponentModel.Win32Exception) { }
            catch (InvalidCastException) { }
            catch (COMException) { }
        }
        if (add == null) return;
        foreach (var group in groups)
        {
            var levels = group.Value;
            if (levels.Count == 0) continue;
            float? initial = null;
            foreach (var level in levels)
            {
                try { initial = level.GetMasterVolume(); break; }
                catch (COMException) { }
            }
            if (!initial.HasValue) continue;
            add(group.Key, (int)Math.Round(initial.Value * 100), v => {
                var context = Guid.Empty;
                bool changed = false;
                foreach (var level in levels)
                {
                    try { level.SetMasterVolume(v / 100f, ref context); changed = true; }
                    catch (COMException) { }
                }
                if (!changed) throw new COMException("Audio sessions ended.");
            });
        }
    }
}

partial class Islet
{
    [DllImport("user32.dll", EntryPoint = "SystemParametersInfoW")]
    static extern bool ReadInput(uint action, uint param, out int result, uint flags);
    [DllImport("user32.dll", EntryPoint = "SystemParametersInfoW")]
    static extern bool WriteInput(uint action, uint param, IntPtr value, uint flags);

    void InputSpeed(Panel panel, string label, uint get, uint set, int min, int max)
    {
        int speed;
        if (!ReadInput(get, 0, out speed, 0)) return;
        Slider(panel, label, min, max, 1, () => speed, v => {
            bool mouse = set == 0x71;
            if (WriteInput(set, mouse ? 0u : (uint)v, mouse ? (IntPtr)v : IntPtr.Zero, 3)) speed = v;
            else Notice("Windows declined the change.");
        }, v => v.ToString(), null);
    }

    void BuildDevices(Panel panel)
    {
        panel.Children.Clear();
        Section(panel, "Mouse and keyboard", null);
        InputSpeed(panel, "Pointer speed", 0x70, 0x71, 1, 20);
        InputSpeed(panel, "Key repeat speed", 10, 11, 0, 31);
        InputSpeed(panel, "Key repeat delay", 22, 23, 0, 3);
        Section(panel, "Default output", "Applies to media, system sounds and calls.");
        panel.Children.Add(Btn("Refresh outputs and apps", () => { BuildDevices(panel); Refit(); }));
        try
        {
            Audio.Outputs((id, name, current) => {
                var button = Btn(name, () => {
                    try { audio.SelectOutput(id); BuildDevices(panel); Refit(); }
                    catch (Exception) { Notice("Windows could not switch outputs. Refresh the list."); }
                });
                if (current) { button.Background = accent; button.Foreground = Surface; }
                button.Margin = new System.Windows.Thickness(0, 3, 0, 0);
                panel.Children.Add(button);
            });
            Section(panel, "Volume by app", "Apps with audio sessions on the default output.");
            int count = 0;
            Audio.Mixer((name, initial, change) => {
                count++;
                int volume = initial;
                Slider(panel, name, 0, 100, 1, () => volume, v => {
                    try { change(v); volume = v; }
                    catch (COMException) { Notice("Audio session ended. Refresh the list."); }
                }, v => v + "%", null);
            });
            if (count == 0) Section(panel, "No audio sessions", "Play something, then refresh.");
        }
        catch (Exception) { Section(panel, "Audio unavailable", "Connect an output and refresh."); }
    }
}
