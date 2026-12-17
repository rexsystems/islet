using System;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using D = System.Drawing;

// The island's material: the desktop behind it, frosted, bent at the rim and lit from the top left,
// with its shadow. Surface and capture share the same pixel grid.
class Glass
{
    // Background work takes two cores at most, so it never crowds out drawing.
    static readonly ParallelOptions Quiet = new ParallelOptions { MaxDegreeOfParallelism = 2 };

    class Frame { public byte[] Soft, Frost; public int[] Toned; public bool Clear; }

    public readonly WriteableBitmap Surface;
    public volatile bool Open, Off, Clear;
    public volatile bool TopPill = true; // the closed pill sits inside the captured area
    volatile int originX, originY;
    public volatile bool Captured = true; // whether the island shows up in screen captures, its own included
    public Color Tint;
    public bool Tinted;
    readonly int width, height;
    readonly int[] pixels;
    volatile Frame frame;
    Int32Rect drawn;

    readonly double scale;
    public volatile bool Stopped, Paused;
    public Glass(int width, int height, double scale = 1)
    {
        this.scale = scale;
        this.width = width; this.height = height;
        pixels = new int[width * height];
        Surface = new WriteableBitmap(width, height, 96, 96, PixelFormats.Pbgra32, null);
    }

    // An open, screen-visible island must not recapture itself during a resize.
    public void KeepBackground(Glass previous)
    {
        var old = previous.frame;
        if (old == null) return;
        var next = new Frame { Soft = new byte[pixels.Length * 4], Frost = new byte[pixels.Length * 4],
            Toned = new int[pixels.Length], Clear = old.Clear };
        Parallel.For(0, height, Quiet, y => {
            int row = y * previous.height / height * previous.width;
            for (int x = 0; x < width; x++)
            {
                int src = row + x * previous.width / width, dst = y * width + x;
                next.Toned[dst] = old.Toned[src];
                for (int c = 0; c < 3; c++)
                {
                    next.Soft[dst * 4 + c] = old.Soft[src * 4 + c];
                    next.Frost[dst * 4 + c] = old.Frost[src * 4 + c];
                }
            }
        });
        frame = next;
    }

    public void Move(int x, int y)
    {
        if (x == originX && y == originY) return;
        originX = x; originY = y;
        if (!Captured || !Open) frame = null;
    }

    public void Watch(D.Rectangle screen, Dispatcher ui, Action changed)
    {
        originX = screen.X; originY = screen.Y;
        var thread = new Thread(() =>
        {
            // Buffers are reused: allocating megabytes per capture made the garbage collector stall the animation.
            int bytes = width * height * 4;
            byte[] raw = new byte[bytes], last = new byte[bytes], scratch = new byte[bytes], middle = new byte[bytes];
            Frame spare = null;
            bool have = false;
            int closedFor = 0;
            using (var small = new D.Bitmap(width, height))
            using (var grab = D.Graphics.FromImage(small))
            while (!Stopped && !ui.HasShutdownStarted)
            {
                bool self = Captured;
                Thread.Sleep(self ? 300 : Open ? 40 : 200);
                if (Stopped || Off || Paused) continue;
                // While the island is in its own captures, refresh only when closed.
                closedFor = self && Open ? 0 : closedFor + 1;
                if (self && closedFor < 2) continue;
                try
                {
                    int x = originX, y = originY;
                    grab.CopyFromScreen(x, y, 0, 0, screen.Size);
                    if (self && Open) continue;
                    var data = small.LockBits(new D.Rectangle(0, 0, width, height), D.Imaging.ImageLockMode.ReadOnly,
                        D.Imaging.PixelFormat.Format32bppArgb);
                    Marshal.Copy(data.Scan0, raw, 0, bytes);
                    small.UnlockBits(data);
                    if (self && TopPill) CoverPill(raw);

                    bool clear = Clear;
                    var shown = frame;
                    if (have && shown != null && shown.Clear == clear && Same(raw, last)) continue;
                    if (self && Open) continue; // the island opened meanwhile: leave the processor to the animation
                    Buffer.BlockCopy(raw, 0, last, 0, bytes);
                    have = true;

                    var next = spare ?? new Frame { Soft = new byte[bytes], Frost = new byte[bytes], Toned = new int[width * height] };
                    Blur(raw, next.Soft, scratch, (int)Math.Round(2 * scale));
                    Blur(next.Soft, middle, scratch, (int)Math.Round(10 * scale));
                    Blur(middle, next.Frost, scratch, (int)Math.Round(10 * scale));
                    next.Clear = clear;
                    Tone(next);
                    if (Stopped || x != originX || y != originY) continue;
                    frame = next;
                    spare = shown;
                    ui.BeginInvoke(DispatcherPriority.Background, changed);
                }
                catch (Exception e)
                {
                    // Capture is refused on the lock screen and secure desktop. Fall back to solid and retry.
                    if (!(e is ExternalException || e is System.ComponentModel.Win32Exception)) throw;
                    frame = null; have = false;
                }
            }
        });
        thread.IsBackground = true;
        thread.Priority = ThreadPriority.BelowNormal;
        thread.Start();
    }

    // Mirrors the rows below the pill and its shadow over the area they occupy.
    void CoverPill(byte[] image)
    {
        int Half = (int)(250 * scale), Depth = (int)(130 * scale);
        int left = (width / 2 - Half) * 4, count = Half * 2 * 4;
        for (int y = 0; y < Depth; y++)
            Buffer.BlockCopy(image, (Depth * 2 - 1 - y) * width * 4 + left, image, y * width * 4 + left, count);
    }

    static bool Same(byte[] a, byte[] b)
    {
        for (int i = 0; i < a.Length; i++) if (a[i] != b[i]) return false;
        return true;
    }

    void Blur(byte[] source, byte[] result, byte[] across, int radius)
    {
        Pass(source, across, height, width, 4, width * 4, radius);
        Pass(across, result, width, height, width * 4, 4, radius);
    }

    static void Pass(byte[] from, byte[] to, int lines, int length, int step, int lineStep, int radius)
    {
        int span = radius * 2 + 1;
        Parallel.For(0, lines, Quiet, line =>
        {
            for (int channel = 0; channel < 3; channel++)
            {
                int start = line * lineStep + channel, sum = 0;
                for (int i = -radius; i <= radius; i++) sum += from[start + Math.Max(0, Math.Min(length - 1, i)) * step];
                for (int i = 0; i < length; i++)
                {
                    to[start + i * step] = (byte)(sum / span);
                    sum += from[start + Math.Min(length - 1, i + radius + 1) * step] - from[start + Math.Max(0, i - radius) * step];
                }
            }
        });
    }

    // The flat middle of the glass is coloured once per capture, so drawing a frame only copies it.
    void Tone(Frame f)
    {
        double mix = f.Clear ? 0.8 : 0;
        Parallel.For(0, height, Quiet, y =>
        {
            for (int x = 0; x < width; x++)
            {
                int i = (y * width + x) * 4;
                double b = f.Frost[i] + (f.Soft[i] - f.Frost[i]) * mix;
                double g = f.Frost[i + 1] + (f.Soft[i + 1] - f.Frost[i + 1]) * mix;
                double r = f.Frost[i + 2] + (f.Soft[i + 2] - f.Frost[i + 2]) * mix;
                Map(ref r, ref g, ref b, f.Clear, 0);
                f.Toned[y * width + x] = Channel(r, 1) << 16 | Channel(g, 1) << 8 | Channel(b, 1);
            }
        });
    }

    // Brightness is capped so white text stays readable over a white window.
    static void Map(ref double r, ref double g, ref double b, bool clear, double lift)
    {
        double luma = 0.2126 * r + 0.7152 * g + 0.0722 * b;
        double target = Math.Min(16 + luma * (clear ? 0.72 : 0.55), clear ? 90 : 80) + lift;
        r = target + (r - luma) * 1.15; g = target + (g - luma) * 1.15; b = target + (b - luma) * 1.15;
    }

    public void Draw(double left, double top, double w, double h, double radius)
    {
        var now = Off ? null : frame;
        bool off = Off, tinted = Tinted && !Off;
        var tint = Tint;
        int x0 = Math.Max(0, (int)((left - 34) * scale)), y0 = Math.Max(0, (int)((top - 26) * scale));
        int x1 = Math.Min(width, (int)Math.Ceiling((left + w + 34) * scale)), y1 = Math.Min(height, (int)Math.Ceiling((top + h + 42) * scale));
        radius = Math.Min(radius, Math.Min(w, h) / 2);
        double cx = left + w / 2, cy = top + h / 2, bezel = Math.Min(24, h / 2);
        double halfW = w / 2 - radius, halfH = h / 2 - radius;

        for (int y = drawn.Y; y < drawn.Y + drawn.Height; y++) Array.Clear(pixels, y * width + drawn.X, drawn.Width);

        Parallel.For(y0, y1, y =>
        {
            for (int x = x0; x < x1; x++)
            {
                double px = (x + 0.5) / scale - cx, py = (y + 0.5) / scale - cy;
                double qx = Math.Abs(px) - halfW, qy = Math.Abs(py) - halfH;
                double outside, nx, ny;
                if (qx > 0 && qy > 0)
                {
                    double length = Math.Sqrt(qx * qx + qy * qy);
                    outside = length - radius; nx = qx / length; ny = qy / length;
                }
                else if (qx > qy) { outside = qx - radius; nx = 1; ny = 0; }
                else { outside = qy - radius; nx = 0; ny = 1; }

                double alpha = 0.5 - outside * scale;
                if (alpha < 1)
                {
                    // Shadow: the same shape, dropped 8 units and fading out.
                    double sy = Math.Abs(py - 8) - halfH;
                    double far = qx > 0 && sy > 0 ? Math.Sqrt(qx * qx + sy * sy) - radius : Math.Max(qx, sy) - radius;
                    double fade = far <= -12 ? 1 : far >= 24 ? 0 : (24 - far) * (24 - far) / 1296;
                    double dark = 0.42 * fade;
                    if (alpha <= 0) { pixels[y * width + x] = (int)(dark * 255) << 24; continue; }
                }
                else alpha = 1;

                double depth = Math.Max(0, -outside);
                double t = depth < bezel ? 1 - depth / bezel : 0;
                double r = off ? 0 : 30, g = off ? 0 : 30, b = off ? 0 : 36;
                double shine = 0;
                if (now != null)
                {
                    if (t == 0)
                    {
                        int flat = now.Toned[y * width + x];
                        r = flat >> 16; g = (flat >> 8) & 255; b = flat & 255;
                    }
                    else
                    {
                        // The rim samples from further out, which squeezes the surroundings into it like a lens.
                        double sx = px < 0 ? -nx : nx, sn = py < 0 ? -ny : ny;
                        double bend = t * t * 28 * scale, clear = Math.Max(t * t, now.Clear ? 0.8 : 0);
                        b = Sample(now, x + sx * bend * 0.9, y + sn * bend * 0.9, 0, clear);
                        g = Sample(now, x + sx * bend, y + sn * bend, 1, clear);
                        r = Sample(now, x + sx * bend * 1.1, y + sn * bend * 1.1, 2, clear);
                        Map(ref r, ref g, ref b, now.Clear, t * t * t * 30);
                    }
                }
                // The cover's colour spills into the glass from the corner where the cover sits.
                if (tinted)
                {
                    double fx = x / scale - left - 70, fy = y / scale - top - 80;
                    double wash = 0.3 * Math.Max(0, 1 - Math.Sqrt(fx * fx + fy * fy) / 420);
                    r += (tint.R * 0.62 - r) * wash; g += (tint.G * 0.62 - g) * wash; b += (tint.B * 0.62 - b) * wash;
                }
                if (t > 0)
                {
                    double facing = Math.Abs((px < 0 ? -nx : nx) * -0.45 + (py < 0 ? -ny : ny) * -0.89);
                    double edge = depth < 1.8 ? 1 - depth / 1.8 : 0;
                    shine = off ? edge * 24 : edge * (35 + 150 * facing * facing) + t * t * t * 18 * facing;
                }

                // Edge pixels are blended over the shadow underneath them.
                int a = (int)((alpha + 0.42 * (1 - alpha)) * 255);
                pixels[y * width + x] = a << 24 | Channel(r + shine, alpha) << 16 | Channel(g + shine, alpha) << 8 | Channel(b + shine, alpha);
            }
        });

        var next = new Int32Rect(x0, y0, Math.Max(0, x1 - x0), Math.Max(0, y1 - y0));
        var dirty = drawn.IsEmpty ? next : Union(drawn, next);
        drawn = next;
        Surface.WritePixels(dirty, pixels, width * 4, dirty.X, dirty.Y);
    }

    double Sample(Frame f, double x, double y, int channel, double clear)
    {
        int i = (Math.Max(0, Math.Min(height - 1, (int)y)) * width + Math.Max(0, Math.Min(width - 1, (int)x))) * 4 + channel;
        return f.Frost[i] + (f.Soft[i] - f.Frost[i]) * clear;
    }

    static int Channel(double value, double alpha)
    {
        return (int)(Math.Max(0, Math.Min(255, value)) * alpha);
    }

    static Int32Rect Union(Int32Rect a, Int32Rect b)
    {
        int x = Math.Min(a.X, b.X), y = Math.Min(a.Y, b.Y);
        return new Int32Rect(x, y, Math.Max(a.X + a.Width, b.X + b.Width) - x, Math.Max(a.Y + a.Height, b.Y + b.Height) - y);
    }
}
