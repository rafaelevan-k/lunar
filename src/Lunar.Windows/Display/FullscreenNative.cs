using System.Runtime.InteropServices;
using Lunar.Application.Shell.Models;
using Lunar.Windows.Interop;
using Lunar.Windows.Shell;

namespace Lunar.Windows.Display;

/// <summary>The Windows calls behind <see cref="WindowsFullscreenMonitor"/>, so its decisions can be tested. Handles never leave this layer.</summary>
internal interface IFullscreenNative
{
    /// <summary>The display's bounds and work area in physical pixels; false when there is no such display.</summary>
    bool TryGetDisplay(string displayId, out PixelRect bounds, out PixelRect workArea);

    /// <summary>The window in front, or null when there is none (for a moment, while windows change); false when it cannot be read.</summary>
    bool TryGetFrontWindow(out FrontWindow? window);

    /// <summary>Whether one of the top-level windows is like that. Their bounds are what can be seen of them.</summary>
    bool AnyWindow(Func<FrontWindow, bool> isLike);

    bool IsFront(nint hwnd);

    /// <summary>The thread of the window in front, or 0 when there is none or it is Lunar's.</summary>
    uint FrontThread();

    /// <summary>An out-of-context hook delivered on the calling thread; thread 0 means every thread. Returns 0 when refused.</summary>
    nint Hook(uint firstEvent, uint lastEvent, uint thread, WinEventCallback callback);

    void Unhook(nint hook);
}

internal static class FullscreenEvents
{
    internal const uint Foreground = 0x0003;
    internal const uint MoveSizeEnd = 0x000B;
    internal const uint MinimizeStart = 0x0016;
    internal const uint MinimizeEnd = 0x0017;
    internal const uint LocationChange = 0x800B;

    private const uint WmQuit = 0x0012;

    /// <summary>Physical pixels for this thread, and a message queue, so a quit message posted right away is not lost.</summary>
    internal static uint PrepareCurrentThread()
    {
        NativeMethods.SetThreadDpiAwarenessContext(NativeMethods.PerMonitorAwareV2);
        _ = PeekMessage(out _, IntPtr.Zero, 0, 0, 0);
        return GetCurrentThreadId();
    }

    internal static void PostQuit(uint threadId) => PostThreadMessage(threadId, WmQuit, IntPtr.Zero, IntPtr.Zero);

    [DllImport("kernel32.dll")]
    private static extern uint GetCurrentThreadId();

    [DllImport("user32.dll", EntryPoint = "PeekMessageW")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool PeekMessage(out NativeMethods.Msg message, IntPtr hwnd, uint first, uint last, uint remove);

    [DllImport("user32.dll", EntryPoint = "PostThreadMessageW")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool PostThreadMessage(uint thread, uint message, IntPtr wParam, IntPtr lParam);
}

internal sealed class User32Fullscreen : IFullscreenNative
{
    private const int GwlStyle = -16;
    private const int GwlExStyle = -20;
    private const uint WsCaption = 0x00C00000;
    private const uint WsThickFrame = 0x00040000;
    private const uint WsExAside = 0x08000000 | 0x80 | 0x20; // never active, tool window, lets the pointer through
    private const int DwmaExtendedFrame = 9;
    private const int DwmaCloaked = 14;
    private const uint WinEventOutOfContext = 0;
    private const uint WinEventSkipOwnProcess = 2;

    private static readonly uint OwnProcess = (uint)System.Environment.ProcessId;

    public bool TryGetDisplay(string displayId, out PixelRect bounds, out PixelRect workArea)
    {
        PixelRect? foundBounds = null, foundWork = null;
        InPhysicalPixels(() => NativeMethods.EnumDisplayMonitors(IntPtr.Zero, IntPtr.Zero, (monitor, _, _, _) =>
        {
            var info = new NativeMethods.MonitorInfoEx { Size = Marshal.SizeOf<NativeMethods.MonitorInfoEx>() };
            if (NativeMethods.GetMonitorInfo(monitor, ref info) && string.Equals(info.Device, displayId, StringComparison.OrdinalIgnoreCase))
                (foundBounds, foundWork) = (ToRect(info.Monitor), ToRect(info.Work));
            return foundBounds is null;
        }, IntPtr.Zero));
        bounds = foundBounds ?? new PixelRect(0, 0, 0, 0);
        workArea = foundWork ?? bounds;
        return foundBounds is not null;
    }

    public bool TryGetFrontWindow(out FrontWindow? window)
    {
        window = null;
        var hwnd = GetForegroundWindow();
        if (hwnd == 0)
            return true;

        NativeMethods.Rect rect = default;
        var read = false;
        InPhysicalPixels(() => read = GetWindowRect(hwnd, out rect));
        if (!read)
            return false;
        window = Describe(hwnd, rect);
        return true;
    }

    public bool AnyWindow(Func<FrontWindow, bool> isLike)
    {
        var found = false;
        NativeEnum next = (hwnd, _) =>
        {
            if (!IsWindowVisible(hwnd) || IsIconic(hwnd))
                return true;
            if (DwmGetWindowAttribute(hwnd, DwmaExtendedFrame, out NativeMethods.Rect seen, Marshal.SizeOf<NativeMethods.Rect>()) == 0 || GetWindowRect(hwnd, out seen))
                found = isLike(Describe(hwnd, seen));
            return !found;
        };
        InPhysicalPixels(() => EnumWindows(next, 0));
        return found;
    }

    private static FrontWindow Describe(nint hwnd, NativeMethods.Rect rect)
    {
        _ = GetWindowThreadProcessId(hwnd, out var process);
        var name = new char[64];
        var length = GetClassName(hwnd, name, name.Length);
        var cloaked = DwmGetWindowAttribute(hwnd, DwmaCloaked, out int value, sizeof(int)) == 0 && value != 0;
        var style = (uint)GetWindowLong(hwnd, GwlStyle);
        return new FrontWindow(
            ToRect(rect),
            HasFrame: (style & WsCaption) == WsCaption || (style & WsThickFrame) != 0,
            IsMaximized: IsZoomed(hwnd),
            IsShown: IsWindowVisible(hwnd) && !IsIconic(hwnd) && !cloaked,
            IsWindowsShell: hwnd == GetShellWindow() || FullscreenRule.IsShellClass(new string(name, 0, length)),
            IsLunar: process == OwnProcess,
            IsAside: ((uint)GetWindowLong(hwnd, GwlExStyle) & WsExAside) != 0);
    }

    public bool IsFront(nint hwnd) => GetForegroundWindow() == hwnd;

    public uint FrontThread()
    {
        var hwnd = GetForegroundWindow();
        if (hwnd == 0)
            return 0;
        var thread = GetWindowThreadProcessId(hwnd, out var process);
        return process == OwnProcess ? 0 : thread;
    }

    public nint Hook(uint firstEvent, uint lastEvent, uint thread, WinEventCallback callback) =>
        SetWinEventHook(firstEvent, lastEvent, 0, callback, 0, thread, WinEventOutOfContext | (thread == 0 ? 0 : WinEventSkipOwnProcess));

    public void Unhook(nint hook) => UnhookWinEvent(hook);

    private static PixelRect ToRect(NativeMethods.Rect r) => new(r.Left, r.Top, Math.Max(0, r.Right - r.Left), Math.Max(0, r.Bottom - r.Top));

    private static void InPhysicalPixels(Action read)
    {
        var previous = NativeMethods.SetThreadDpiAwarenessContext(NativeMethods.PerMonitorAwareV2);
        try
        {
            read();
        }
        finally
        {
            if (previous != IntPtr.Zero)
                NativeMethods.SetThreadDpiAwarenessContext(previous);
        }
    }

    private delegate bool NativeEnum(nint hwnd, nint data);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool EnumWindows(NativeEnum next, nint data);

    [DllImport("dwmapi.dll")]
    private static extern int DwmGetWindowAttribute(nint hwnd, int attribute, out NativeMethods.Rect value, int size);

    [DllImport("user32.dll")]
    private static extern nint GetForegroundWindow();

    [DllImport("user32.dll")]
    private static extern nint GetShellWindow();

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetWindowRect(nint hwnd, out NativeMethods.Rect rect);

    [DllImport("user32.dll", EntryPoint = "GetWindowLongW")]
    private static extern int GetWindowLong(nint hwnd, int index);

    [DllImport("user32.dll", EntryPoint = "GetClassNameW", CharSet = CharSet.Unicode)]
    private static extern int GetClassName(nint hwnd, [Out] char[] name, int length);

    [DllImport("user32.dll")]
    private static extern uint GetWindowThreadProcessId(nint hwnd, out uint process);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool IsZoomed(nint hwnd);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool IsIconic(nint hwnd);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool IsWindowVisible(nint hwnd);

    [DllImport("dwmapi.dll")]
    private static extern int DwmGetWindowAttribute(nint hwnd, int attribute, out int value, int size);

    [DllImport("user32.dll")]
    private static extern nint SetWinEventHook(uint eventMin, uint eventMax, nint module, WinEventCallback callback, uint process, uint thread, uint flags);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool UnhookWinEvent(nint hook);
}
