using System.Runtime.InteropServices;
using Lunar.Application.Shell.Models;
using Lunar.Windows.Interop;

namespace Lunar.Windows.Shell;

/// <summary>The native calls behind <see cref="WindowsPointerClickWatcher"/>. Handles never leave this layer.</summary>
internal static class RawMouseNative
{
    internal const uint WmInput = 0x00FF;

    /// <summary>HWND_MESSAGE: a window that is never shown or listed.</summary>
    internal static readonly IntPtr MessageOnlyParent = new(-3);

    private const ushort GenericDesktopPage = 0x01;
    private const ushort MouseUsage = 0x02;
    private const uint RidevRemove = 0x00000001;
    private const uint RidevInputSink = 0x00000100;
    private const uint RidInput = 0x10000003;
    private const uint RimTypeMouse = 0;
    private const uint MonitorDefaultToNearest = 2;

    private const int SmCxScreen = 0;
    private const int SmCyScreen = 1;
    private const int SmCxDrag = 68;
    private const int SmCyDrag = 69;
    private const int SmXVirtualScreen = 76;
    private const int SmYVirtualScreen = 77;
    private const int SmCxVirtualScreen = 78;
    private const int SmCyVirtualScreen = 79;

    internal static bool SetMouseSink(IntPtr window) => Register(RidevInputSink, window);

    internal static bool RemoveMouse() => Register(RidevRemove, IntPtr.Zero);

    /// <summary>True when this process has a Raw Input registration for the mouse.</summary>
    internal static bool IsMouseRegistered()
    {
        uint count = 0;
        var size = (uint)Marshal.SizeOf<RawInputDevice>();
        _ = GetRegisteredRawInputDevices(null, ref count, size);
        if (count == 0)
            return false;

        var devices = new RawInputDevice[count];
        return GetRegisteredRawInputDevices(devices, ref count, size) != uint.MaxValue
               && devices.Any(d => d is { UsagePage: GenericDesktopPage, Usage: MouseUsage });
    }

    internal static bool TryRead(IntPtr rawInput, out RawMouseReport report)
    {
        var size = (uint)Marshal.SizeOf<RawInput>();
        var read = GetRawInputData(rawInput, RidInput, out var data, ref size, (uint)Marshal.SizeOf<RawInputHeader>());
        if (read is 0 or uint.MaxValue || data.Header.Type != RimTypeMouse)
        {
            report = default;
            return false;
        }

        report = new RawMouseReport(data.Flags, data.ButtonFlags, data.LastX, data.LastY);
        return true;
    }

    internal static PixelRect Screen(bool wholeDesktop) => wholeDesktop
        ? new PixelRect(GetSystemMetrics(SmXVirtualScreen), GetSystemMetrics(SmYVirtualScreen), GetSystemMetrics(SmCxVirtualScreen), GetSystemMetrics(SmCyVirtualScreen))
        : new PixelRect(0, 0, GetSystemMetrics(SmCxScreen), GetSystemMetrics(SmCyScreen));

    internal static bool IsOwnWindow(PixelPoint point)
    {
        var window = WindowFromPoint(new Point { X = point.X, Y = point.Y });
        return window != IntPtr.Zero
               && GetWindowThreadProcessId(window, out var process) != 0
               && process == (uint)System.Environment.ProcessId;
    }

    internal static (int X, int Y) DragThreshold(PixelPoint point)
    {
        var monitor = MonitorFromPoint(new Point { X = point.X, Y = point.Y }, MonitorDefaultToNearest);
        var dpi = NativeMethods.GetDpiForMonitor(monitor, NativeMethods.MDT_EFFECTIVE_DPI, out var x, out _) == 0 && x > 0
            ? x
            : DisplayInfo.BaselineDpi;
        return (GetSystemMetricsForDpi(SmCxDrag, dpi), GetSystemMetricsForDpi(SmCyDrag, dpi));
    }

    private static bool Register(uint flags, IntPtr window) => RegisterRawInputDevices(
        [new RawInputDevice { UsagePage = GenericDesktopPage, Usage = MouseUsage, Flags = flags, Target = window }],
        1, (uint)Marshal.SizeOf<RawInputDevice>());

    [StructLayout(LayoutKind.Sequential)]
    private struct Point
    {
        public int X;
        public int Y;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct RawInputDevice
    {
        public ushort UsagePage;
        public ushort Usage;
        public uint Flags;
        public IntPtr Target;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct RawInputHeader
    {
        public uint Type;
        public uint Size;
        public IntPtr Device;
        public IntPtr WParam;
    }

    /// <summary>RAWINPUT for a mouse on x64: a 24-byte header, then RAWMOUSE.</summary>
    [StructLayout(LayoutKind.Explicit, Size = 48)]
    private struct RawInput
    {
        [FieldOffset(0)]
        public RawInputHeader Header;

        [FieldOffset(24)]
        public ushort Flags;

        [FieldOffset(28)]
        public ushort ButtonFlags;

        [FieldOffset(36)]
        public int LastX;

        [FieldOffset(40)]
        public int LastY;
    }

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool RegisterRawInputDevices([In] RawInputDevice[] devices, uint count, uint size);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern uint GetRegisteredRawInputDevices([Out] RawInputDevice[]? devices, ref uint count, uint size);

    [DllImport("user32.dll")]
    private static extern uint GetRawInputData(IntPtr rawInput, uint command, out RawInput data, ref uint size, uint headerSize);

    [DllImport("user32.dll")]
    private static extern IntPtr WindowFromPoint(Point point);

    [DllImport("user32.dll")]
    private static extern uint GetWindowThreadProcessId(IntPtr window, out uint process);

    [DllImport("user32.dll")]
    private static extern IntPtr MonitorFromPoint(Point point, uint flags);

    [DllImport("user32.dll")]
    private static extern int GetSystemMetrics(int index);

    [DllImport("user32.dll")]
    private static extern int GetSystemMetricsForDpi(int index, uint dpi);
}
