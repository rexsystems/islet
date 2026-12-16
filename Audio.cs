using System;
using System.Runtime.InteropServices;

// Reads the default output device: master volume, mute and the current loudness. It never records audio.
public class Audio
{
    [ComImport, Guid("BCDE0395-E52F-467C-8E3D-C4579291692E")] class Enumerator { }

    [Guid("A95664D2-9614-4F35-A746-DE8DB63617E6"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IMMDeviceEnumerator
    {
        [PreserveSig] int EnumAudioEndpoints(int flow, int mask, out IntPtr devices);
        [PreserveSig] int GetDefaultAudioEndpoint(int flow, int role, out IMMDevice device);
    }

    [Guid("D666063F-1587-4E43-81F1-B948E807363F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IMMDevice
    {
        [PreserveSig] int Activate(ref Guid iid, int context, IntPtr parameters, [MarshalAs(UnmanagedType.IUnknown)] out object result);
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
}
