using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Threading;

namespace Lunar.Desktop.Spike.Motion;

/// <summary>
/// Looks at the screen itself, once per refresh, and notes when the picture under a thin column changed. WPF's own frame times say when it
/// asked for a frame; this says when one arrived. It copies only that column, compares it with the one before and keeps nothing else.
/// </summary>
internal sealed class ScreenWatcher(int x, int y, int height) : IDisposable
{
    private readonly Stopwatch _clock = Stopwatch.StartNew();
    private readonly List<double> _changes = [];
    private readonly object _gate = new();
    private volatile bool _stop;
    private Thread? _thread;

    public void Start()
    {
        _thread = new Thread(Run) { IsBackground = true, Priority = ThreadPriority.AboveNormal };
        _thread.Start();
    }

    /// <summary>The times between changes since the last call, in milliseconds.</summary>
    public List<double> Take()
    {
        lock (_gate)
        {
            var gaps = new List<double>();
            for (var i = 1; i < _changes.Count; i++)
                gaps.Add(_changes[i] - _changes[i - 1]);
            _changes.Clear();
            return gaps;
        }
    }

    public void Dispose()
    {
        _stop = true;
        _thread?.Join();
    }

    private void Run()
    {
        var screen = GetDC(0);
        var memory = CreateCompatibleDC(screen);
        var info = new BitmapInfo { Size = 40, Width = 1, Height = -height, Planes = 1, Bits = 32 };
        var bitmap = CreateDIBSection(screen, ref info, 0, out var bits, 0, 0);
        var old = SelectObject(memory, bitmap);
        var before = new int[height];
        var now = new int[height];
        while (!_stop)
        {
            _ = DwmFlush();
            BitBlt(memory, 0, 0, 1, height, screen, x, y, 0x00CC0020);
            _ = GdiFlush();
            Marshal.Copy(bits, now, 0, height);
            if (!now.AsSpan().SequenceEqual(before))
            {
                lock (_gate)
                    _changes.Add(_clock.Elapsed.TotalMilliseconds);
                (before, now) = (now, before);
            }
        }

        SelectObject(memory, old);
        DeleteObject(bitmap);
        DeleteDC(memory);
        _ = ReleaseDC(0, screen);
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

    [DllImport("dwmapi.dll")]
    private static extern int DwmFlush();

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
