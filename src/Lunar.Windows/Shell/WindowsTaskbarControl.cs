using System.Diagnostics;
using System.Runtime.InteropServices;
using Lunar.Application.Abstractions.Diagnostics;
using Lunar.Application.Abstractions.Shell;
using Lunar.Application.Shell.Models;
using Lunar.Domain.Shared;
using Lunar.Windows.Interop;

namespace Lunar.Windows.Shell;

/// <summary>
/// <see cref="ITaskbarControl"/> (ADR-0049, proven in BE-69): <c>SHAppBarMessage</c> lets the taskbar hide itself, and once it has slid away its
/// window is hidden too, or it would slide in over the dock. In the other order Explorer shows it again. Hiding itself is one choice for all displays, so
/// on the others the taskbar stays within reach at its edge (FE-77).
/// </summary>
public sealed class WindowsTaskbarControl : ITaskbarControl
{
    private const int Attempts = 3;
    private const int SliverPx = 8; // what an auto-hidden taskbar leaves on the display, at any scale
    private static readonly TimeSpan SlideTimeout = TimeSpan.FromSeconds(1.5);
    private static readonly TimeSpan Poll = TimeSpan.FromMilliseconds(50);
    private static readonly TimeSpan Settle = TimeSpan.FromMilliseconds(300);
    private static readonly TimeSpan BackTimeout = TimeSpan.FromSeconds(2);
    private static readonly TimeSpan QuietTime = TimeSpan.FromMilliseconds(250);
    private static readonly TimeSpan StartTimeout = TimeSpan.FromSeconds(2);

    private readonly ITaskbarNative _native;
    private readonly IDiagnosticLog? _log;
    private readonly Lock _gate = new();
    private Listener? _listener;
    private volatile PixelRect? _display; // where it is kept away
    private bool _disposed;

    public WindowsTaskbarControl(IDiagnosticLog? log = null)
        : this(new User32Taskbar(), log)
    {
    }

    internal WindowsTaskbarControl(ITaskbarNative native, IDiagnosticLog? log = null)
    {
        _native = native;
        _log = log;
    }

    public event Action? Renewed;

    /// <summary>The hidden window that listens, or zero; for tests, which tell it alone that there is a new taskbar.</summary>
    internal nint ListenerWindow => _listener?.Window ?? 0;

    public Result<bool> HidesItself() => _native.Bars().Count == 0
        ? Result.Failure<bool>(NoTaskbar())
        : Result.Success(_native.HidesItself());

    public async Task<Result> StepAsideAsync(PixelRect display, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(display);
        _display = display;
        try
        {
            for (var attempt = 0; attempt < Attempts; attempt++)
            {
                if (_native.Bars().Count == 0)
                    return Result.Failure(NoTaskbar());
                _native.SetHidesItself(true);
                var clock = Stopwatch.StartNew();
                while (clock.Elapsed < SlideTimeout && Kept().Any(bar => _native.VisibleThickness(bar) > SliverPx))
                    await Task.Delay(Poll, ct).ConfigureAwait(false);
                foreach (var bar in _native.Bars())
                {
                    if (IsKept(bar))
                        _native.Show(bar, false);
                    else if (!_native.IsShown(bar))
                        _native.Show(bar, true); // the dock was there before
                }

                await Task.Delay(Settle, ct).ConfigureAwait(false);
                if (_native.HidesItself() && _native.Bars().Count > 0 && Kept().All(bar => !_native.IsShown(bar)))
                    return Result.Success();
            }
        }
        catch (OperationCanceledException)
        {
            return Result.Cancelled();
        }

        return Result.Failure(new OperationError(ErrorCode.Unsupported, "The Windows taskbar did not step aside."));
    }

    // A display may have no taskbar at all: then there is nothing to keep away.
    private IEnumerable<nint> Kept() => _native.Bars().Where(IsKept);

    private bool IsKept(nint bar) => _native.DisplayOf(bar) == _display;

    public Result PutBack(bool hidesItself)
    {
        var bars = _native.Bars();
        if (bars.Count == 0)
            return Result.Failure(NoTaskbar());
        _native.SetHidesItself(hidesItself);
        // Explorer hides it once more for a moment after that change, so it counts as back only when it has stayed.
        var clock = Stopwatch.StartNew();
        var since = clock.Elapsed;
        while (clock.Elapsed < BackTimeout)
        {
            var steady = _native.HidesItself() == hidesItself;
            foreach (var bar in _native.Bars().Where(bar => !_native.IsShown(bar)))
            {
                steady = false;
                _native.Show(bar, true);
            }

            if (!steady)
                since = clock.Elapsed;
            else if (clock.Elapsed - since >= Settle)
                return Result.Success();
            Thread.Sleep(Poll);
        }

        return Result.Failure(new OperationError(ErrorCode.Unsupported, "The Windows taskbar did not come back."));
    }

    public Result Watch()
    {
        lock (_gate)
        {
            if (_disposed)
                return Result.Failure(new OperationError(ErrorCode.InvalidInput, "The taskbar control is closed."));
            if (_listener is not null)
                return Result.Success();
            var listener = new Listener(this);
            if (!listener.WaitUntilReady(StartTimeout))
            {
                listener.Close();
                return Result.Failure(new OperationError(ErrorCode.IoFailure, "Lunar could not listen for a new taskbar."));
            }

            _listener = listener;
            return Result.Success();
        }
    }

    public void StopWatching()
    {
        lock (_gate)
        {
            _listener?.Close();
            _listener = null;
        }
    }

    public void Dispose()
    {
        lock (_gate)
            _disposed = true;
        StopWatching();
    }

    /// <summary>Calls the handlers on the thread pool and isolates one that throws; internal so tests need no new taskbar.</summary>
    internal void Publish() => ThreadPool.QueueUserWorkItem(_ =>
    {
        try
        {
            Renewed?.Invoke();
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            _log?.Write(new DiagnosticEvent(DiagnosticLevel.Error, "taskbar.handler.failed", "Shell", "Renewed", ErrorCode.Unexpected, ExceptionType: ex.GetType()));
        }
    });

    private static OperationError NoTaskbar() => new(ErrorCode.DeviceUnavailable, "Windows shows no taskbar now.");

    /// <summary>A hidden top-level window (a message-only one gets no broadcasts) on a thread of its own, which sleeps until Windows says something.</summary>
    private sealed class Listener
    {
        private const uint WmDisplayChange = 0x007E;
        private const uint WmTimer = 0x0113;
        private const uint ObjectShown = 0x8002;
        private readonly WindowsTaskbarControl _owner;
        private readonly TaskCompletionSource<IntPtr> _window = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private readonly uint _taskbarCreated = TaskbarNative.RegisterWindowMessage("TaskbarCreated");
        private readonly TaskbarNative.WinEventCallback _onShown;
        private volatile bool _closed;

        public Listener(WindowsTaskbarControl owner)
        {
            _owner = owner;
            _onShown = OnShown;
            new Thread(Run) { IsBackground = true, Name = "Lunar.TaskbarWatcher" }.Start();
        }

        public bool WaitUntilReady(TimeSpan timeout) => _window.Task.Wait(timeout) && _window.Task.Result != IntPtr.Zero;

        public nint Window => _window.Task.IsCompletedSuccessfully ? _window.Task.Result : 0;

        public void Close()
        {
            _closed = true;
            if (_window.Task.IsCompletedSuccessfully && _window.Task.Result != IntPtr.Zero)
                NativeMethods.PostMessage(_window.Task.Result, NativeMethods.WM_CLOSE, IntPtr.Zero, IntPtr.Zero);
        }

        private void Run()
        {
            var className = "Lunar.TaskbarWatcher." + Guid.NewGuid().ToString("N");
            var instance = NativeMethods.GetModuleHandle(null);
            NativeMethods.WndProc wndProc = HandleMessage;
            var registered = false;
            nint hook = 0;
            try
            {
                var windowClass = new NativeMethods.WndClassEx
                {
                    Size = Marshal.SizeOf<NativeMethods.WndClassEx>(),
                    WndProc = wndProc,
                    Instance = instance,
                    ClassName = className
                };
                registered = NativeMethods.RegisterClassEx(ref windowClass) != 0;
                var window = registered
                    ? NativeMethods.CreateWindowEx(0, className, null, 0, 0, 0, 0, 0, IntPtr.Zero, IntPtr.Zero, instance, IntPtr.Zero)
                    : IntPtr.Zero;
                _window.TrySetResult(window);
                if (window == IntPtr.Zero)
                    return;
                // Explorer also shows its taskbar again without a word, as after a change of the free part of a display.
                hook = TaskbarNative.SetWinEventHook(ObjectShown, ObjectShown, 0, _onShown, TaskbarNative.ProcessOf(TaskbarNative.FindWindowEx(0, 0, "Shell_TrayWnd", null)), 0, 0);
                if (_closed)
                    NativeMethods.DestroyWindow(window);
                while (NativeMethods.GetMessage(out var message, IntPtr.Zero, 0, 0) > 0)
                    NativeMethods.DispatchMessage(ref message);
            }
            finally
            {
                _window.TrySetResult(IntPtr.Zero);
                if (hook != 0)
                    TaskbarNative.UnhookWinEvent(hook);
                if (registered)
                    NativeMethods.UnregisterClass(className, instance);
                GC.KeepAlive(wndProc);
            }
        }

        // On the thread of this window. A burst is one event, after a moment of quiet.
        private void OnShown(nint hook, uint happened, nint window, int thing, int child, uint thread, uint time)
        {
            if (thing == 0 && !_closed && _owner.Kept().Contains(window))
                TaskbarNative.SetTimer(Window, 1, (uint)QuietTime.TotalMilliseconds, 0);
        }

        private IntPtr HandleMessage(IntPtr hwnd, uint message, IntPtr wParam, IntPtr lParam)
        {
            switch (message)
            {
                case NativeMethods.WM_CLOSE:
                    NativeMethods.DestroyWindow(hwnd);
                    return IntPtr.Zero;
                case WmTimer:
                    TaskbarNative.KillTimer(hwnd, 1);
                    if (!_closed && _owner.Kept().Any(_owner._native.IsShown))
                        _owner.Publish();
                    return IntPtr.Zero;
                case NativeMethods.WM_DESTROY:
                    NativeMethods.PostQuitMessage(0);
                    return IntPtr.Zero;
                default:
                    if (!_closed && (message == WmDisplayChange || (message == _taskbarCreated && message != 0)))
                        _owner.Publish();
                    return NativeMethods.DefWindowProc(hwnd, message, wParam, lParam);
            }
        }
    }
}

/// <summary>The native calls behind <see cref="WindowsTaskbarControl"/>, so its order of work can be tested.</summary>
internal interface ITaskbarNative
{
    /// <summary>The taskbar of the main display first, then those of the other displays.</summary>
    IReadOnlyList<nint> Bars();

    bool HidesItself();

    void SetHidesItself(bool value);

    bool IsShown(nint bar);

    /// <summary>The bounds of the display that a taskbar belongs to, also while it is hidden or has slid away.</summary>
    PixelRect DisplayOf(nint bar);

    void Show(nint bar, bool shown);

    /// <summary>How much of a shown taskbar is on its display, in pixels across; 0 when it is hidden.</summary>
    int VisibleThickness(nint bar);
}

internal sealed class User32Taskbar : ITaskbarNative
{
    private const string MainClass = "Shell_TrayWnd";
    private const uint GetState = 4;
    private const uint SetState = 10;
    private const nuint AutoHide = 1;
    private const int Hidden = 0;
    private const int ShownNotActivated = 8;

    public IReadOnlyList<nint> Bars()
    {
        List<nint> bars = [];
        if (TaskbarNative.FindWindowEx(0, 0, MainClass, null) is not 0 and var main)
            bars.Add(main);
        for (var other = TaskbarNative.FindWindowEx(0, 0, "Shell_SecondaryTrayWnd", null); other != 0; other = TaskbarNative.FindWindowEx(0, other, "Shell_SecondaryTrayWnd", null))
            bars.Add(other);
        return bars;
    }

    public bool HidesItself()
    {
        var data = TaskbarNative.NewData();
        return (TaskbarNative.SHAppBarMessage(GetState, ref data) & AutoHide) != 0;
    }

    public void SetHidesItself(bool value)
    {
        var data = TaskbarNative.NewData();
        data.Window = TaskbarNative.FindWindowEx(0, 0, MainClass, null);
        var state = TaskbarNative.SHAppBarMessage(GetState, ref data);
        data.Param = (nint)(value ? state | AutoHide : state & ~AutoHide);
        TaskbarNative.SHAppBarMessage(SetState, ref data);
    }

    public bool IsShown(nint bar) => TaskbarNative.IsWindowVisible(bar);

    public void Show(nint bar, bool shown) => TaskbarNative.ShowWindow(bar, shown ? ShownNotActivated : Hidden);

    public PixelRect DisplayOf(nint bar)
    {
        var display = AreaOf(bar);
        return new PixelRect(display.Left, display.Top, display.Right - display.Left, display.Bottom - display.Top);
    }

    // One that has slid down lies for the most part on a display below, if there is one: its upper edge tells where it belongs.
    private static TaskbarNative.Rect AreaOf(nint bar)
    {
        if (TaskbarNative.GetWindowRect(bar, out var area) && area.Right - area.Left > area.Bottom - area.Top)
        {
            var display = TaskbarNative.MonitorAreaAt((area.Left + area.Right) / 2, area.Top);
            if (area.Bottom >= display.Bottom && area.Top < display.Bottom)
                return display;
        }

        return TaskbarNative.MonitorArea(bar);
    }

    public int VisibleThickness(nint bar)
    {
        if (!IsShown(bar) || !TaskbarNative.GetWindowRect(bar, out var area))
            return 0;
        var display = AreaOf(bar);
        var width = Math.Min(area.Right, display.Right) - Math.Max(area.Left, display.Left);
        var height = Math.Min(area.Bottom, display.Bottom) - Math.Max(area.Top, display.Top);
        return Math.Max(0, Math.Min(width, height));
    }
}

internal static class TaskbarNative
{
    [StructLayout(LayoutKind.Sequential)]
    internal struct Rect
    {
        public int Left, Top, Right, Bottom;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct AppBarData
    {
        public uint Size;
        public nint Window;
        public uint Callback;
        public uint Edge;
        public Rect Area;
        public nint Param;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MonitorInfo
    {
        public int Size;
        public Rect Monitor;
        public Rect Work;
        public uint Flags;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Point
    {
        public int X, Y;
    }

    internal static AppBarData NewData() => new() { Size = (uint)Marshal.SizeOf<AppBarData>() };

    internal static Rect MonitorArea(nint window)
    {
        var info = new MonitorInfo { Size = Marshal.SizeOf<MonitorInfo>() };
        return GetMonitorInfo(MonitorFromWindow(window, 2), ref info) ? info.Monitor : default;
    }

    internal static Rect MonitorAreaAt(int x, int y)
    {
        var info = new MonitorInfo { Size = Marshal.SizeOf<MonitorInfo>() };
        return GetMonitorInfo(MonitorFromPoint(new Point { X = x, Y = y }, 2), ref info) ? info.Monitor : default;
    }

    internal delegate void WinEventCallback(nint hook, uint happened, nint window, int thing, int child, uint thread, uint time);

    internal static uint ProcessOf(nint window)
    {
        _ = GetWindowThreadProcessId(window, out var process);
        return process;
    }

    [DllImport("user32.dll")]
    internal static extern nint SetWinEventHook(uint first, uint last, nint module, WinEventCallback callback, uint process, uint thread, uint flags);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static extern bool UnhookWinEvent(nint hook);

    [DllImport("user32.dll")]
    internal static extern nuint SetTimer(nint window, nuint id, uint milliseconds, nint callback);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static extern bool KillTimer(nint window, nuint id);

    [DllImport("user32.dll")]
    private static extern uint GetWindowThreadProcessId(nint window, out uint process);

    [DllImport("shell32.dll")]
    internal static extern nuint SHAppBarMessage(uint message, ref AppBarData data);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    internal static extern nint FindWindowEx(nint parent, nint after, string name, string? title);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    internal static extern uint RegisterWindowMessage(string name);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static extern bool ShowWindow(nint window, int how);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static extern bool IsWindowVisible(nint window);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static extern bool GetWindowRect(nint window, out Rect area);

    [DllImport("user32.dll")]
    private static extern nint MonitorFromPoint(Point point, uint flags);

    [DllImport("user32.dll")]
    private static extern nint MonitorFromWindow(nint window, uint flags);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetMonitorInfo(nint monitor, ref MonitorInfo info);
}
