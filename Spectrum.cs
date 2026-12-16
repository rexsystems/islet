using System;
using System.Runtime.InteropServices;
using System.Threading;

// The default output's sound split into four frequency bands (bass to treble) for the equalizer,
// read from a WASAPI loopback stream. Samples are analysed in memory as they arrive and never kept.
// Runs only while Want is set; Bands() is null when there is no recent sound to show.
public class Spectrum
{
    [ComImport, Guid("BCDE0395-E52F-467C-8E3D-C4579291692E")] class Enumerator { }

    [Guid("A95664D2-9614-4F35-A746-DE8DB63617E6"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IMMDeviceEnumerator
    {
        [PreserveSig] int EnumAudioEndpoints(int flow, int mask, out IntPtr devices);
        [PreserveSig] int GetDefaultAudioEndpoint(int flow, int role, out IMMDevice device);
        [PreserveSig] int GetDevice([MarshalAs(UnmanagedType.LPWStr)] string id, out IMMDevice device);
    }

    [Guid("D666063F-1587-4E43-81F1-B948E807363F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IMMDevice
    {
        [PreserveSig] int Activate(ref Guid iid, int context, IntPtr parameters, [MarshalAs(UnmanagedType.IUnknown)] out object result);
        [PreserveSig] int OpenPropertyStore(int access, out IntPtr store);
        [PreserveSig] int GetId([MarshalAs(UnmanagedType.LPWStr)] out string id);
    }

    // Method order matters for COM.
    [Guid("1CB9AD4C-DBFA-4c32-B178-C2F568A703B2"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IAudioClient
    {
        [PreserveSig] int Initialize(int shareMode, int streamFlags, long bufferDuration, long periodicity, IntPtr format, IntPtr sessionGuid);
        [PreserveSig] int GetBufferSize(out uint frames);
        [PreserveSig] int GetStreamLatency(out long latency);
        [PreserveSig] int GetCurrentPadding(out uint padding);
        [PreserveSig] int IsFormatSupported(int shareMode, IntPtr format, out IntPtr closest);
        [PreserveSig] int GetMixFormat(out IntPtr format);
        [PreserveSig] int GetDevicePeriod(out long defaultPeriod, out long minimumPeriod);
        [PreserveSig] int Start();
        [PreserveSig] int Stop();
        [PreserveSig] int Reset();
        [PreserveSig] int SetEventHandle(IntPtr handle);
        [PreserveSig] int GetService(ref Guid iid, [MarshalAs(UnmanagedType.IUnknown)] out object service);
    }

    [Guid("C8ADBD64-E71E-48a0-A4DE-185C395CD317"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IAudioCaptureClient
    {
        [PreserveSig] int GetBuffer(out IntPtr data, out uint frames, out uint flags, out ulong devicePosition, out ulong qpcPosition);
        [PreserveSig] int ReleaseBuffer(uint frames);
        [PreserveSig] int GetNextPacketSize(out uint frames);
    }

    const int Size = 2048, Hop = 1024;
    const int Loopback = 0x00020000, Silent = 0x2;
    static readonly Guid FloatFormat = new Guid("00000003-0000-0010-8000-00aa00389b71");
    static readonly Guid PcmFormat = new Guid("00000001-0000-0010-8000-00aa00389b71");
    // Band edges in Hz: bass, low mids, high mids, treble.
    static readonly double[] Edges = { 40, 250, 1000, 4000, 14000 };

    public volatile bool Want;
    public volatile string Output = "";
    readonly object gate = new object();
    readonly float[] bands = new float[4];
    string capturedOutput;
    DateTime updated = DateTime.MinValue;

    public Spectrum()
    {
        var thread = new Thread(Run) { IsBackground = true, Name = "Islet spectrum" };
        thread.SetApartmentState(ApartmentState.MTA);
        thread.Start();
    }

    // 0..1 per band, or null when nothing has been heard for a moment.
    public float[] Bands()
    {
        lock (gate)
        {
            if (capturedOutput != Output || (DateTime.UtcNow - updated).TotalMilliseconds > 400) return null;
            return (float[])bands.Clone();
        }
    }

    void Run()
    {
        while (true)
        {
            if (!Want) { Thread.Sleep(250); continue; }
            try { Capture(); }
            catch (COMException) { }
            catch (InvalidCastException) { }
            lock (gate) { capturedOutput = null; }
            Thread.Sleep(350);
        }
    }

    // One loopback session on the current default output; returns when it is no longer wanted,
    // when the default output changes, or when Windows stops the stream.
    void Capture()
    {
        IMMDevice device;
        var devices = (IMMDeviceEnumerator)new Enumerator();
        var output = Output;
        if ((output == "" ? devices.GetDefaultAudioEndpoint(0, 1, out device) : devices.GetDevice(output, out device)) != 0) return;
        string id;
        device.GetId(out id);

        var clientId = typeof(IAudioClient).GUID;
        object raw;
        if (device.Activate(ref clientId, 23, IntPtr.Zero, out raw) != 0) return;
        var client = (IAudioClient)raw;
        IntPtr format;
        if (client.GetMixFormat(out format) != 0) return;
        try
        {
            int tag = Marshal.ReadInt16(format, 0) & 0xFFFF;
            int channels = Marshal.ReadInt16(format, 2);
            int rate = Marshal.ReadInt32(format, 4);
            int bits = Marshal.ReadInt16(format, 14);
            bool isFloat = tag == 3, isPcm = tag == 1;
            if (tag == 0xFFFE)
            {
                var sub = new byte[16];
                Marshal.Copy(format + 24, sub, 0, 16);
                var subFormat = new Guid(sub);
                isFloat = subFormat == FloatFormat; isPcm = subFormat == PcmFormat;
            }
            if (channels < 1 || rate <= 0 || !((isFloat && bits == 32) || (isPcm && bits == 16))) return;
            if (client.Initialize(0, Loopback, 2000000, 0, format, IntPtr.Zero) != 0) return;

            var captureId = typeof(IAudioCaptureClient).GUID;
            object service;
            if (client.GetService(ref captureId, out service) != 0) return;
            var capture = (IAudioCaptureClient)service;
            if (client.Start() != 0) return;
            try { Read(capture, channels, rate, isFloat, devices, id, output); }
            finally { client.Stop(); }
        }
        finally { Marshal.FreeCoTaskMem(format); }
    }

    void Read(IAudioCaptureClient capture, int channels, int rate, bool isFloat, IMMDeviceEnumerator devices, string id, string output)
    {
        var ring = new float[channels][];
        for (int c = 0; c < channels; c++) ring[c] = new float[Size];
        var next = new float[4];
        int filled = 0;
        var re = new double[Size];
        var im = new double[Size];
        var window = new double[Size];
        for (int i = 0; i < Size; i++) window[i] = 0.5 - 0.5 * Math.Cos(2 * Math.PI * i / Size);
        var lastCheck = DateTime.Now;
        var floats = new float[4096];
        var shorts = new short[4096];

        while (Want && Output == output)
        {
            Thread.Sleep(15);
            // The default output can change, for example to headphones.
            if (output == "" && (DateTime.Now - lastCheck).TotalSeconds > 1)
            {
                lastCheck = DateTime.Now;
                IMMDevice now;
                string nowId = null;
                if (devices.GetDefaultAudioEndpoint(0, 1, out now) == 0) now.GetId(out nowId);
                if (nowId != id) return;
            }
            uint packet;
            if (capture.GetNextPacketSize(out packet) != 0) return;
            while (packet > 0)
            {
                IntPtr data; uint frames, flags; ulong position, qpc;
                if (capture.GetBuffer(out data, out frames, out flags, out position, out qpc) != 0) return;
                int count = (int)frames * channels;
                bool silent = (flags & Silent) != 0;
                if (!silent)
                {
                    if (isFloat) { if (floats.Length < count) floats = new float[count]; Marshal.Copy(data, floats, 0, count); }
                    else { if (shorts.Length < count) shorts = new short[count]; Marshal.Copy(data, shorts, 0, count); }
                }
                for (int f = 0; f < frames; f++)
                {
                    for (int c = 0; c < channels; c++)
                        ring[c][filled] = silent ? 0 : isFloat ? floats[f * channels + c] : shorts[f * channels + c] / 32768f;
                    if (++filled == Size)
                    {
                        // Combine band levels after the FFT. Opposite-phase stereo must not cancel.
                        Array.Clear(next, 0, next.Length);
                        foreach (var channel in ring)
                        {
                            Analyse(channel, re, im, window, rate, next);
                            Array.Copy(channel, Hop, channel, 0, Size - Hop);
                        }
                        lock (gate) { Array.Copy(next, bands, 4); updated = DateTime.UtcNow; capturedOutput = output; }
                        filled = Size - Hop;
                    }
                }
                capture.ReleaseBuffer(frames);
                if (capture.GetNextPacketSize(out packet) != 0) return;
            }
        }
    }

    internal static void Analyse(float[] ring, double[] re, double[] im, double[] window, int rate, float[] next)
    {
        for (int i = 0; i < Size; i++) { re[i] = ring[i] * window[i]; im[i] = 0; }
        Fft(re, im);
        for (int b = 0; b < 4; b++)
        {
            int lo = Math.Max(1, (int)(Edges[b] / rate * Size));
            int hi = Math.Min(Size / 2, Math.Max(lo + 1, (int)(Edges[b + 1] / rate * Size)));
            double energy = 0;
            for (int k = lo; k < hi; k++) energy += re[k] * re[k] + im[k] * im[k];
            if (hi <= lo) continue;
            energy /= hi - lo;
            // Power in dB, mapped from about -60..0 dB to 0..1.
            double db = 10 * Math.Log10(Math.Max(energy, 1e-12)) - 20 * Math.Log10(Size / 4.0);
            next[b] = (float)Math.Max(next[b], Math.Min(1, (db + 60) / 60));
        }
    }

    // In-place radix-2 FFT.
    static void Fft(double[] re, double[] im)
    {
        int n = re.Length;
        for (int i = 1, j = 0; i < n; i++)
        {
            int bit = n >> 1;
            for (; (j & bit) != 0; bit >>= 1) j ^= bit;
            j ^= bit;
            if (i < j) { var t = re[i]; re[i] = re[j]; re[j] = t; t = im[i]; im[i] = im[j]; im[j] = t; }
        }
        for (int len = 2; len <= n; len <<= 1)
        {
            double angle = -2 * Math.PI / len;
            double wr = Math.Cos(angle), wi = Math.Sin(angle);
            for (int i = 0; i < n; i += len)
            {
                double cr = 1, ci = 0;
                for (int k = 0; k < len / 2; k++)
                {
                    int a = i + k, b = a + len / 2;
                    double xr = re[b] * cr - im[b] * ci, xi = re[b] * ci + im[b] * cr;
                    re[b] = re[a] - xr; im[b] = im[a] - xi;
                    re[a] += xr; im[a] += xi;
                    double nr = cr * wr - ci * wi;
                    ci = cr * wi + ci * wr; cr = nr;
                }
            }
        }
    }
}
