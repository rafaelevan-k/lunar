using System.Runtime.InteropServices;
using Lunar.Application.Shell.Models;
using Lunar.Windows.Interop;
using Lunar.Windows.Shell;

namespace Lunar.Windows.Capture;

/// <summary>
/// A part of the screen as it would look without Lunar (ADR-0051): every window there, from the desktop up, is drawn as a live thumbnail into a window
/// that nobody sees, and that window is read. Unlike a copy of the screen it never holds Lunar's own windows, so those may be in screenshots while their
/// glass does not show itself. No window is read by name, and the picture stays in memory. Made, used and disposed on one thread.
/// </summary>
internal sealed class WindowsBehind : IScreenCopy
{
    private const uint ToolWindow = 0x80;
    private const uint NoActivate = 0x08000000;
    private const uint Popup = 0x80000000;
    private const uint ShowNoActivate = 0x0010 | 0x0040;
    private const uint RenderFullContent = 2;
    private const int Cloak = 13;
    private const int Cloaked = 14;
    private const int ExtendedFrame = 9;
    private const nint Bottom = 1;

    private readonly Func<nint, bool> _leavesOut;
    private readonly List<Source> _shown = [];
    private nint _host;
    private nint _screen;
    private nint _memory;
    private nint _bitmap;
    private nint _before;
    private nint _bits;
    private PixelRect _area = new(0, 0, 0, 0);

    /// <param name="leavesOut">The windows that are not behind: Lunar's own.</param>
    public WindowsBehind(Func<nint, bool> leavesOut) => _leavesOut = leavesOut;

    /// <summary>A window of this process.</summary>
    internal static bool IsOwn(nint window)
    {
        _ = GetWindowThreadProcessId(window, out var process);
        return process == (uint)System.Environment.ProcessId;
    }

    public bool Copy(PixelRect area, int[] pixels)
    {
        var dpi = NativeMethods.SetThreadDpiAwarenessContext(NativeMethods.PerMonitorAwareV2); // one pixel is one pixel, whatever the display
        try
        {
            if (area != _area && !Open(area))
                return false;
            if (Follow())
                _ = DwmFlush(); // drawn before it is read
            if (!PrintWindow(_host, _memory, RenderFullContent))
                return false;
            _ = GdiFlush();
            Marshal.Copy(_bits, pixels, 0, pixels.Length);
            return true;
        }
        finally
        {
            if (dpi != IntPtr.Zero)
                NativeMethods.SetThreadDpiAwarenessContext(dpi);
        }
    }

    public void Dispose()
    {
        Forget();
        CloseBitmap();
        if (_host != 0)
            NativeMethods.DestroyWindow(_host);
        _host = 0;
        _area = new PixelRect(0, 0, 0, 0);
    }

    private bool Open(PixelRect area)
    {
        CloseBitmap();
        _area = new PixelRect(0, 0, 0, 0);
        if (_host == 0)
        {
            _host = NativeMethods.CreateWindowEx(ToolWindow | NoActivate, "Static", string.Empty, Popup, area.X, area.Y, area.Width, area.Height, 0, 0, 0, 0);
            var yes = 1;
            if (_host == 0 || DwmSetWindowAttribute(_host, Cloak, ref yes, sizeof(int)) != 0)
                return false; // it must never be seen
            User32CaptureAffinity.MarkWindow(_host); // left out of captures it would be black, also for this
        }

        _screen = GetDC(0);
        _memory = CreateCompatibleDC(_screen);
        var info = new BitmapInfo { Size = 40, Width = area.Width, Height = -area.Height, Planes = 1, Bits = 32 }; // negative: rows from the top
        _bitmap = CreateDIBSection(_screen, ref info, 0, out _bits, 0, 0);
        if (_screen == 0 || _memory == 0 || _bitmap == 0 || _bits == 0 || !SetWindowPos(_host, Bottom, area.X, area.Y, area.Width, area.Height, ShowNoActivate))
            return false;
        _before = SelectObject(_memory, _bitmap);
        _area = area;
        Forget(); // all have another place now
        return true;
    }

    // The same windows at the same places need nothing: Windows keeps the thumbnails live.
    private bool Follow()
    {
        var behind = Behind();
        if (behind.Count == _shown.Count && behind.Zip(_shown).All(pair => pair.First.Window == pair.Second.Window && pair.First.Place == pair.Second.Place))
            return false;
        if (!behind.Select(source => source.Window).SequenceEqual(_shown.Select(source => source.Window)))
        {
            Forget();
            foreach (var source in behind)
            {
                if (DwmRegisterThumbnail(_host, source.Window, out var thumbnail) == 0)
                    _shown.Add(source with { Thumbnail = thumbnail });
            }
        }
        else
        {
            for (var i = 0; i < behind.Count; i++)
                _shown[i] = behind[i] with { Thumbnail = _shown[i].Thumbnail };
        }

        foreach (var source in _shown)
            Draw(source);
        return true;
    }

    /// <summary>The visible windows over this area, the lowest first. Below one that covers all of it only the desktop counts.</summary>
    private List<Source> Behind()
    {
        List<Source> found = [];
        var desktop = GetShellWindow();
        NativeEnum next = (window, _) =>
        {
            if (!IsWindowVisible(window) || IsIconic(window) || !TryPlace(window, out var place, out var whole) || !Meets(place) || window == _host || _leavesOut(window))
                return true;
            found.Add(new Source(window, place, whole, 0));
            return !place.Contains(_area);
        };
        EnumWindows(next, 0);
        if (desktop != 0 && found.All(source => source.Window != desktop) && TryPlace(desktop, out var seen, out var all))
            found.Add(new Source(desktop, seen, all, 0)); // a window may let some of it through
        found.Reverse();
        return found;
    }

    // What can be seen of it, and the whole with its invisible frame.
    private static bool TryPlace(nint window, out PixelRect place, out PixelRect whole)
    {
        place = whole = new PixelRect(0, 0, 0, 0);
        if (DwmGetWindowAttribute(window, Cloaked, out int cloaked, sizeof(int)) == 0 && cloaked != 0)
            return false;
        if (!GetWindowRect(window, out var rect))
            return false;
        if (DwmGetWindowAttribute(window, ExtendedFrame, out NativeMethods.Rect frame, Marshal.SizeOf<NativeMethods.Rect>()) != 0)
            frame = rect;
        whole = Of(rect);
        place = Of(frame);
        return place is { Width: > 0, Height: > 0 };
    }

    private static PixelRect Of(NativeMethods.Rect rect) => new(rect.Left, rect.Top, Math.Max(0, rect.Right - rect.Left), Math.Max(0, rect.Bottom - rect.Top));

    private bool Meets(PixelRect place) => place.X < _area.Right && _area.X < place.Right && place.Y < _area.Bottom && _area.Y < place.Bottom;

    private void Draw(Source source)
    {
        // All of the window at its place; what is outside the area is cut off. Asking for a part of it instead is not safe: whether Windows counts that part
        // from the corner of the window or of what can be seen is not the same in every version. Its size tells which of the two the thumbnail is.
        var place = DwmQueryThumbnailSourceSize(source.Thumbnail, out var size) == 0 && (size.Width, size.Height) == (source.Place.Width, source.Place.Height) ? source.Place : source.Whole;
        var how = new ThumbnailProperties
        {
            Flags = 1 | 4 | 8, // the place, how solid, visible
            To = new NativeMethods.Rect { Left = place.X - _area.X, Top = place.Y - _area.Y, Right = place.Right - _area.X, Bottom = place.Bottom - _area.Y },
            Opacity = 255,
            Visible = 1
        };
        _ = DwmUpdateThumbnailProperties(source.Thumbnail, ref how); // a window that has just closed is gone at the next look
    }

    private void Forget()
    {
        foreach (var source in _shown)
            _ = DwmUnregisterThumbnail(source.Thumbnail);
        _shown.Clear();
    }

    private void CloseBitmap()
    {
        if (_before != 0)
            SelectObject(_memory, _before);
        if (_bitmap != 0)
            DeleteObject(_bitmap);
        if (_memory != 0)
            DeleteDC(_memory);
        if (_screen != 0)
            _ = ReleaseDC(0, _screen);
        (_before, _bitmap, _memory, _screen, _bits) = (0, 0, 0, 0, 0);
    }

    private sealed record Source(nint Window, PixelRect Place, PixelRect Whole, nint Thumbnail);

    private delegate bool NativeEnum(nint window, nint data);

    [StructLayout(LayoutKind.Sequential)]
    private struct ThumbnailProperties
    {
        public uint Flags;
        public NativeMethods.Rect To;
        public NativeMethods.Rect From;
        public byte Opacity;
        public int Visible;
        public int ClientAreaOnly;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct SourceSize
    {
        public int Width;
        public int Height;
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
        public int XPelsPerMeter;
        public int YPelsPerMeter;
        public int Used;
        public int Important;
        public int Colors;
    }

    [DllImport("dwmapi.dll")]
    private static extern int DwmRegisterThumbnail(nint to, nint from, out nint thumbnail);

    [DllImport("dwmapi.dll")]
    private static extern int DwmUnregisterThumbnail(nint thumbnail);

    [DllImport("dwmapi.dll")]
    private static extern int DwmUpdateThumbnailProperties(nint thumbnail, ref ThumbnailProperties how);

    [DllImport("dwmapi.dll")]
    private static extern int DwmQueryThumbnailSourceSize(nint thumbnail, out SourceSize size);

    [DllImport("dwmapi.dll")]
    private static extern int DwmFlush();

    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(nint window, int attribute, ref int value, int size);

    [DllImport("dwmapi.dll")]
    private static extern int DwmGetWindowAttribute(nint window, int attribute, out int value, int size);

    [DllImport("dwmapi.dll")]
    private static extern int DwmGetWindowAttribute(nint window, int attribute, out NativeMethods.Rect value, int size);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool EnumWindows(NativeEnum next, nint data);

    [DllImport("user32.dll")]
    private static extern nint GetShellWindow();

    [DllImport("user32.dll")]
    private static extern uint GetWindowThreadProcessId(nint window, out uint process);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool IsWindowVisible(nint window);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool IsIconic(nint window);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetWindowRect(nint window, out NativeMethods.Rect rect);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetWindowPos(nint window, nint after, int x, int y, int width, int height, uint how);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool PrintWindow(nint window, nint dc, uint how);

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
    private static extern int GdiFlush();

    [DllImport("gdi32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool DeleteObject(nint thing);

    [DllImport("gdi32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool DeleteDC(nint dc);
}
