using System;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using D = System.Drawing;

// The island's material: the desktop behind it, frosted, bent at the rim and lit from the top left.
// One pixel of Surface equals one WPF unit, so no coordinate conversion is needed while drawing.
class Glass
{
    class Frame { public byte[] Soft, Frost; }

    public readonly WriteableBitmap Surface;
    public volatile bool Open;
    public Color Tint;
    public bool Tinted, Clear;
    public volatile bool Off;
    readonly int width, height;
    readonly int[] pixels;
    volatile Frame frame;
    Int32Rect drawn;

    public Glass(int width, int height)
    {
        this.width = width; this.height = height;
        pixels = new int[width * height];
        Surface = new WriteableBitmap(width, height, 96, 96, PixelFormats.Pbgra32, null);
    }

    // The island stays visible to screen sharing, so it appears in these captures too. The glass therefore
    // refreshes only while closed, and fills the spot under the pill from the clear strip below it.
    public void Watch(D.Rectangle screen, Dispatcher ui, Action changed)
    {
        var thread = new Thread(() =>
        {
            byte[] last = null;
            int closedFor = 0;
            using (var full = new D.Bitmap(screen.Width, screen.Height))
            using (var small = new D.Bitmap(width, height))
            using (var grab = D.Graphics.FromImage(full))
            using (var shrink = D.Graphics.FromImage(small))
            while (!ui.HasShutdownStarted)
            {
                Thread.Sleep(300);
                // One idle turn after closing, so the shrunken island is what is on screen.
                closedFor = Open || Off ? 0 : closedFor + 1;
                if (closedFor < 2) continue;
                try
                {
                    grab.CopyFromScreen(screen.X, screen.Y, 0, 0, screen.Size);
                    shrink.DrawImage(full, 0, 0, width, height);
                    if (Open) continue;
                    var raw = Read(small);
                    CoverPill(raw);
                    if (last == null || !Same(raw, last))
                    {
                        last = raw;
                        var soft = Blur(raw, 2);
                        frame = new Frame { Soft = soft, Frost = Blur(Blur(soft, 10), 10) };
                        ui.BeginInvoke(DispatcherPriority.Render, changed);
                    }
                }
                catch (Exception e)
                {
                    // Capture is refused on the lock screen and secure desktop. Fall back to solid and retry.
                    if (!(e is ExternalException || e is System.ComponentModel.Win32Exception)) throw;
                    frame = null; last = null;
                }
            }
        });
        thread.IsBackground = true;
        thread.Start();
    }

    // Mirrors the rows below the pill and its shadow over the area they occupy.
    void CoverPill(byte[] image)
    {
        const int Half = 250, Depth = 94;
        int left = (width / 2 - Half) * 4, count = Half * 2 * 4;
        for (int y = 0; y < Depth; y++)
            Buffer.BlockCopy(image, (Depth * 2 - 1 - y) * width * 4 + left, image, y * width * 4 + left, count);
    }

    byte[] Read(D.Bitmap bitmap)
    {
        var data = bitmap.LockBits(new D.Rectangle(0, 0, width, height), D.Imaging.ImageLockMode.ReadOnly,
            D.Imaging.PixelFormat.Format32bppArgb);
        var bytes = new byte[width * height * 4];
        Marshal.Copy(data.Scan0, bytes, 0, bytes.Length);
        bitmap.UnlockBits(data);
        return bytes;
    }

    static bool Same(byte[] a, byte[] b)
    {
        for (int i = 0; i < a.Length; i++) if (a[i] != b[i]) return false;
        return true;
    }

    byte[] Blur(byte[] source, int radius)
    {
        var across = new byte[source.Length];
        var result = new byte[source.Length];
        Pass(source, across, height, width, 4, width * 4, radius);
        Pass(across, result, width, height, width * 4, 4, radius);
        return result;
    }

    static void Pass(byte[] from, byte[] to, int lines, int length, int step, int lineStep, int radius)
    {
        int span = radius * 2 + 1;
        for (int line = 0; line < lines; line++)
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
    }

    public void Draw(double left, double top, double w, double h, double radius)
    {
        var now = Off ? null : frame;
        int x0 = Math.Max(0, (int)left - 1), y0 = Math.Max(0, (int)top - 1);
        int x1 = Math.Min(width, (int)Math.Ceiling(left + w) + 1), y1 = Math.Min(height, (int)Math.Ceiling(top + h) + 1);
        radius = Math.Min(radius, Math.Min(w, h) / 2);
        double cx = left + w / 2, cy = top + h / 2, bezel = Math.Min(24, h / 2);

        for (int y = drawn.Y; y < drawn.Y + drawn.Height; y++) Array.Clear(pixels, y * width + drawn.X, drawn.Width);

        for (int y = y0; y < y1; y++)
            for (int x = x0; x < x1; x++)
            {
                double px = x + 0.5 - cx, py = y + 0.5 - cy;
                double qx = Math.Abs(px) - (w / 2 - radius), qy = Math.Abs(py) - (h / 2 - radius);
                double outside, nx, ny;
                if (qx > 0 && qy > 0)
                {
                    double length = Math.Sqrt(qx * qx + qy * qy);
                    outside = length - radius; nx = qx / length; ny = qy / length;
                }
                else if (qx > qy) { outside = qx - radius; nx = 1; ny = 0; }
                else { outside = qy - radius; nx = 0; ny = 1; }

                double alpha = 0.5 - outside;
                if (alpha <= 0) continue;
                if (alpha > 1) alpha = 1;
                if (px < 0) nx = -nx;
                if (py < 0) ny = -ny;

                double depth = Math.Max(0, -outside);
                double t = depth < bezel ? 1 - depth / bezel : 0;
                double r = Off ? 0 : 30, g = Off ? 0 : 30, b = Off ? 0 : 36;
                if (now != null)
                {
                    // The rim samples from further out, which squeezes the surroundings into it like a lens.
                    // Red and blue bend by slightly different amounts, giving the faint colour fringe.
                    double bend = t * t * 28, clear = Math.Max(t * t, Clear ? 0.8 : 0);
                    b = Sample(now, x + nx * bend * 0.9, y + ny * bend * 0.9, 0, clear);
                    g = Sample(now, x + nx * bend, y + ny * bend, 1, clear);
                    r = Sample(now, x + nx * bend * 1.1, y + ny * bend * 1.1, 2, clear);

                    // Brightness is capped so white text stays readable over a white window.
                    double luma = 0.2126 * r + 0.7152 * g + 0.0722 * b;
                    double target = Math.Min(16 + luma * (Clear ? 0.72 : 0.55), Clear ? 90 : 80) + t * t * t * 30;
                    r = target + (r - luma) * 1.15; g = target + (g - luma) * 1.15; b = target + (b - luma) * 1.15;
                }

                // The cover's colour spills into the glass from the corner where the cover sits.
                if (Tinted && !Off)
                {
                    double fx = x - left - 70, fy = y - top - 80;
                    double wash = 0.3 * Math.Max(0, 1 - Math.Sqrt(fx * fx + fy * fy) / 420);
                    r += (Tint.R * 0.62 - r) * wash; g += (Tint.G * 0.62 - g) * wash; b += (Tint.B * 0.62 - b) * wash;
                }

                double facing = Math.Abs(nx * -0.45 + ny * -0.89);
                double edge = depth < 1.8 ? 1 - depth / 1.8 : 0;
                double shine = Off ? edge * 24 : edge * (35 + 150 * facing * facing) + t * t * t * 18 * facing;

                int a = (int)(alpha * 255);
                pixels[y * width + x] = a << 24 | Channel(r + shine, alpha) << 16 | Channel(g + shine, alpha) << 8 | Channel(b + shine, alpha);
            }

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
