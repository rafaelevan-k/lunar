using System;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace Lunar.Desktop.Spike.DockLook;

/// <summary>
/// FE-70: a small blurred copy of what is behind the dock. It copies that part of the screen a few times a second, halves it, and only when it
/// changed blurs it and hands it on. The window itself is left out of screen copies. Nothing is kept or written.
/// </summary>
internal sealed class Backdrop : IDisposable
{
    private readonly Dispatcher _ui;
    private readonly Int32Rect _area;
    private readonly int _blur;
    private readonly double _rate;
    private readonly int _w;
    private readonly int _h;
    private readonly Thread _thread;
    private volatile bool _stop;
    private volatile bool _frozen;

    public Backdrop(Dispatcher ui, Int32Rect area, int blur, double rate)
    {
        _ui = ui;
        _area = area;
        _blur = blur;
        _rate = rate;
        _w = area.Width / 2;
        _h = area.Height / 2;
        Picture = new WriteableBitmap(_w, _h, 96, 96, PixelFormats.Bgr32, null);
        _thread = new Thread(Run) { IsBackground = true, Priority = ThreadPriority.BelowNormal };
    }

    public WriteableBitmap Picture { get; }

    public double CopyMs { get; private set; }

    public double BlurMs { get; private set; }

    public int Looks { get; private set; }

    public int Changes { get; private set; }

    public void Start() => _thread.Start();

    public void Freeze() => _frozen = true;

    public void Dispose()
    {
        _stop = true;
        _thread.Join(1000);
    }

    private void Run()
    {
        var screen = GetDC(0);
        var memory = CreateCompatibleDC(screen);
        var info = new BitmapInfo { Size = 40, Width = _area.Width, Height = -_area.Height, Planes = 1, Bits = 32 };
        var bitmap = CreateDIBSection(screen, ref info, 0, out var bits, 0, 0);
        var old = SelectObject(memory, bitmap);
        var full = new int[_area.Width * _area.Height];
        var half = new int[_w * _h];
        var before = new int[_w * _h];
        var work = new int[_w * _h];
        var clock = new Stopwatch();
        while (!_stop)
        {
            if (!_frozen)
            {
                clock.Restart();
                BitBlt(memory, 0, 0, _area.Width, _area.Height, screen, _area.X, _area.Y, 0x00CC0020);
                _ = GdiFlush();
                Marshal.Copy(bits, full, 0, full.Length);
                CopyMs += clock.Elapsed.TotalMilliseconds;
                Looks++;
                clock.Restart();
                Halve(full, _area.Width, half, _w, _h);
                if (!half.AsSpan().SequenceEqual(before))
                {
                    half.CopyTo(before, 0);
                    for (var pass = 0; pass < 2; pass++)
                    {
                        Box(half, work, _w, _h, _blur, 1, _w);
                        Box(work, half, _h, _w, _blur, _w, 1);
                    }

                    Changes++;
                    BlurMs += clock.Elapsed.TotalMilliseconds;
                    var ready = (int[])half.Clone();
                    _ui.BeginInvoke(DispatcherPriority.Render, () => Picture.WritePixels(new Int32Rect(0, 0, _w, _h), ready, _w * 4, 0));
                }
            }

            Thread.Sleep((int)(1000 / _rate));
        }

        SelectObject(memory, old);
        DeleteObject(bitmap);
        DeleteDC(memory);
        _ = ReleaseDC(0, screen);
    }

    private static void Halve(int[] from, int stride, int[] to, int w, int h)
    {
        for (var y = 0; y < h; y++)
        {
            var a = from.AsSpan(y * 2 * stride, w * 2);
            var b = from.AsSpan(((y * 2) + 1) * stride, w * 2);
            var t = to.AsSpan(y * w, w);
            for (var x = 0; x < w; x++)
                t[x] = Mean(Mean(a[2 * x], a[(2 * x) + 1]), Mean(b[2 * x], b[(2 * x) + 1]));
        }
    }

    private static int Mean(int a, int b) => (int)((((uint)a & 0xFEFEFEFE) >> 1) + (((uint)b & 0xFEFEFEFE) >> 1) + ((uint)a & (uint)b & 0x01010101));

    // One direction of a box blur with a running sum; two passes in both directions look like a soft bell curve.
    private static void Box(int[] from, int[] to, int length, int lines, int radius, int step, int next)
    {
        if (radius == 0)
        {
            from.CopyTo(to, 0);
            return;
        }

        var size = (2 * radius) + 1;
        for (var line = 0; line < lines; line++)
        {
            var start = line * next;
            int r = 0, g = 0, b = 0;
            for (var i = -radius; i <= radius; i++)
            {
                var c = from[start + (Math.Clamp(i, 0, length - 1) * step)];
                r += (c >> 16) & 255;
                g += (c >> 8) & 255;
                b += c & 255;
            }

            for (var i = 0; i < length; i++)
            {
                to[start + (i * step)] = (r / size << 16) | (g / size << 8) | (b / size);
                var into = from[start + (Math.Min(i + radius + 1, length - 1) * step)];
                var outOf = from[start + (Math.Max(i - radius, 0) * step)];
                r += ((into >> 16) & 255) - ((outOf >> 16) & 255);
                g += ((into >> 8) & 255) - ((outOf >> 8) & 255);
                b += (into & 255) - (outOf & 255);
            }
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct BitmapInfo
    {
        public int Size;
        public int Width;
        public int Height;
        public short Planes;
        public short Bits;
        public int Compression;
        public int SizeImage;
        public int XPels;
        public int YPels;
        public int Used;
        public int Important;
        public int Colors;
    }

    [DllImport("user32.dll")]
    private static extern nint GetDC(nint window);

    [DllImport("user32.dll")]
    private static extern int ReleaseDC(nint window, nint dc);

    [DllImport("gdi32.dll")]
    private static extern nint CreateCompatibleDC(nint dc);

    [DllImport("gdi32.dll")]
    private static extern nint CreateDIBSection(nint dc, ref BitmapInfo info, uint usage, out nint bits, nint section, uint offset);

    [DllImport("gdi32.dll")]
    private static extern nint SelectObject(nint dc, nint thing);

    [DllImport("gdi32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool BitBlt(nint dc, int x, int y, int width, int height, nint from, int fromX, int fromY, uint how);

    [DllImport("gdi32.dll")]
    private static extern int GdiFlush();

    [DllImport("gdi32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool DeleteObject(nint thing);

    [DllImport("gdi32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool DeleteDC(nint dc);
}
