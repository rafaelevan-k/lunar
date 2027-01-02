using System.Runtime.InteropServices;
using Lunar.Application.Abstractions.Diagnostics;
using Lunar.Application.Abstractions.Shell;
using Lunar.Application.Dock;
using Lunar.Domain.Shared;
using Lunar.Windows.Display;
using Lunar.Windows.Interop;
using Lunar.Windows.Shell;

namespace Lunar.Windows.Dock;

/// <summary>
/// <see cref="IAppWindows"/> with out-of-context WinEvent hooks on one thread of its own and <c>EnumWindows</c> (ADR-0049): nothing is asked while nothing
/// happens, and no code runs inside other processes. Nothing about a window or an app is logged.
/// </summary>
public sealed class WindowsAppWindows : IAppWindows
{
    private static readonly TimeSpan DefaultQuiet = TimeSpan.FromMilliseconds(120);
    private static readonly TimeSpan LateLook = TimeSpan.FromSeconds(1); // a new window may get its title and its app ID a moment after it is shown
    private static readonly TimeSpan StartTimeout = TimeSpan.FromSeconds(2);
    private static readonly TimeSpan FrontTimeout = TimeSpan.FromMilliseconds(600);

    private readonly IAppWindowNative _native;
    private readonly TimeSpan _quiet;
    private readonly IDiagnosticLog? _log;
    private readonly Lock _gate = new();
    private readonly Timer _timer;
    private readonly Timer _late;
    private readonly Lock _readGate = new();
    private readonly Dictionary<nint, (uint Process, string App, long SeenAt)> _apps = []; // under _readGate
    private Listener? _listener;
    private bool _waiting; // under _gate
    private bool _disposed;

    public WindowsAppWindows(IDiagnosticLog? log = null)
        : this(new User32AppWindows(), DefaultQuiet, log)
    {
    }

    internal WindowsAppWindows(IAppWindowNative native, TimeSpan quiet, IDiagnosticLog? log = null)
    {
        _native = native;
        _quiet = quiet;
        _log = log;
        _timer = new Timer(_ => RaiseChanged(), null, Timeout.InfiniteTimeSpan, Timeout.InfiniteTimeSpan);
        _late = new Timer(_ => RaiseChanged(), null, Timeout.InfiniteTimeSpan, Timeout.InfiniteTimeSpan);
    }

    public event Action? Changed;

    /// <summary>The listening thread, for tests that check nothing is left behind.</summary>
    internal Thread? ListenerThread { get; private set; }

    public Result Start()
    {
        lock (_gate)
        {
            if (_disposed)
                return Result.Failure(new OperationError(ErrorCode.InvalidInput, "The list of windows is closed."));
            if (_listener is not null)
                return Result.Success();
            var listener = new Listener(this);
            ListenerThread = listener.Thread;
            if (!listener.WaitUntilReady(StartTimeout))
            {
                listener.Close();
                _log?.Write(new DiagnosticEvent(DiagnosticLevel.Warning, "dock.windows.listener.failed", "Dock", "Start", ErrorCode.IoFailure));
                return Result.Failure(new OperationError(ErrorCode.IoFailure, "Lunar could not follow the open apps."));
            }

            _listener = listener;
            return Result.Success();
        }
    }

    public void Stop()
    {
        Listener? listener;
        lock (_gate)
        {
            listener = _listener;
            _listener = null;
            _waiting = false;
            if (!_disposed)
            {
                _timer.Change(Timeout.InfiniteTimeSpan, Timeout.InfiniteTimeSpan);
                _late.Change(Timeout.InfiniteTimeSpan, Timeout.InfiniteTimeSpan);
            }
        }

        listener?.Close(); // the thread removes its hooks and ends by itself; never waited for
        lock (_readGate)
            _apps.Clear();
    }

    public void Dispose()
    {
        Stop();
        lock (_gate)
        {
            if (_disposed)
                return;
            _disposed = true;
            _timer.Dispose();
            _late.Dispose();
        }
    }

    public IReadOnlyList<AppWindow> Read()
    {
        lock (_readGate)
        {
            var front = _native.Front();
            List<AppWindow> windows = [];
            HashSet<nint> seen = [];
            foreach (var window in _native.Windows())
            {
                var title = _native.Title(window);
                if (title.Length == 0 || AppOf(window) is not { } app)
                    continue;
                seen.Add(window);
                windows.Add(new AppWindow(window, app, title, _native.IsMinimized(window), window == front));
            }

            foreach (var gone in _apps.Keys.Where(window => !seen.Contains(window)).ToList())
                _apps.Remove(gone);
            return windows;
        }
    }

    public Result BringForward(long window)
    {
        var target = (nint)window;
        if (!_native.Exists(target))
            return Gone();
        if (_native.IsMinimized(target) && !_native.Restore(target))
            return Refused();
        _native.ToFront(target);
        return Until(() => _native.Front() == target) ? Result.Success() : Refused();
    }

    public Result Minimize(long window)
    {
        var target = (nint)window;
        if (!_native.Exists(target))
            return Gone();
        return _native.Minimize(target) && Until(() => _native.IsMinimized(target) || _native.Front() != target) ? Result.Success() : Refused();
    }

    public Result Close(long window)
    {
        var target = (nint)window;
        if (!_native.Exists(target))
            return Gone();
        return _native.AskToClose(target) ? Result.Success() : Refused();
    }

    /// <summary>One WinEvent; internal so tests can feed bursts. Only a top-level window itself counts, not the pointer or a part of a window.</summary>
    internal void OnWindowEvent(uint winEvent, nint window, int objectId, int childId)
    {
        if (window == 0 || objectId != 0 || childId != 0 || !_native.IsTopLevel(window, winEvent == DockEvents.Destroy))
            return;
        lock (_gate)
        {
            if (_disposed)
                return;
            // The first event of a burst starts the wait and the others fall into it, so a busy app cannot put it off for ever.
            if (!_waiting)
            {
                _waiting = true;
                _timer.Change(_quiet, Timeout.InfiniteTimeSpan);
            }

            if (winEvent is DockEvents.Show or DockEvents.Uncloaked)
                _late.Change(LateLook, Timeout.InfiniteTimeSpan);
        }
    }

    private static bool Until(Func<bool> done)
    {
        for (var end = System.Environment.TickCount64 + (long)FrontTimeout.TotalMilliseconds; System.Environment.TickCount64 < end; Thread.Sleep(10))
        {
            if (done())
                return true;
        }

        return done();
    }

    private static Result Gone() => Result.Failure(new OperationError(ErrorCode.InvalidInput, "That window is closed."));

    private static Result Refused() => Result.Failure(new OperationError(ErrorCode.AccessDenied, "Windows does not let Lunar do that with this app."));

    // Under _readGate. Asking Windows whose a window is takes some milliseconds, so it is remembered once the window has had time to say it.
    private string? AppOf(nint window)
    {
        var process = _native.ProcessOf(window);
        var now = System.Environment.TickCount64;
        if (_apps.TryGetValue(window, out var known) && known.Process == process && now - known.SeenAt > LateLook.TotalMilliseconds * 2)
            return known.App;
        if (_native.App(window, process) is not { } app)
            return null;
        _apps[window] = (process, app, known.Process == process ? known.SeenAt : now);
        return app;
    }

    private void RaiseChanged()
    {
        lock (_gate)
        {
            _waiting = false;
            if (_disposed || _listener is null)
                return;
        }

        try
        {
            Changed?.Invoke();
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            _log?.Write(new DiagnosticEvent(DiagnosticLevel.Error, "dock.windows.handler.failed", "Dock", "Changed", ErrorCode.Unexpected, ExceptionType: ex.GetType()));
        }
    }

    /// <summary>The thread that owns the hooks. Windows delivers out-of-context events through its message loop.</summary>
    private sealed class Listener
    {
        private readonly WindowsAppWindows _owner;
        private readonly TaskCompletionSource<bool> _ready = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private readonly WinEventCallback _callback; // kept alive while the hooks exist
        private uint _threadId;
        private volatile bool _closed;

        public Listener(WindowsAppWindows owner)
        {
            _owner = owner;
            _callback = (_, winEvent, window, objectId, childId, _, _) =>
            {
                if (!_closed)
                    _owner.OnWindowEvent(winEvent, window, objectId, childId);
            };
            Thread = new Thread(Run) { IsBackground = true, Name = "Lunar.AppWindows" };
            Thread.Start();
        }

        public Thread Thread { get; }

        public bool WaitUntilReady(TimeSpan timeout) => _ready.Task.Wait(timeout) && _ready.Task.Result;

        public void Close()
        {
            _closed = true;
            if (_ready.Task.IsCompletedSuccessfully && _ready.Task.Result)
                FullscreenEvents.PostQuit(_threadId);
        }

        private void Run()
        {
            List<nint> hooks = [];
            try
            {
                _threadId = FullscreenEvents.PrepareCurrentThread();
                foreach (var (first, last) in DockEvents.Ranges)
                    hooks.Add(_owner._native.Hook(first, last, _callback));
                var installed = !hooks.Contains(0);
                _ready.TrySetResult(installed);
                if (!installed || _closed)
                    return;
                while (NativeMethods.GetMessage(out var message, IntPtr.Zero, 0, 0) > 0)
                    NativeMethods.DispatchMessage(ref message);
            }
            finally
            {
                foreach (var hook in hooks.Where(hook => hook != 0))
                    _owner._native.Unhook(hook);
                _ready.TrySetResult(false);
                GC.KeepAlive(this);
            }
        }
    }
}

internal static class DockEvents
{
    internal const uint Destroy = 0x8001;
    internal const uint Show = 0x8002;
    internal const uint Uncloaked = 0x8018;

    /// <summary>To the front, minimized and restored, gone, shown, hidden, and hidden or shown by Windows itself (Store apps, other desktops).</summary>
    internal static readonly (uint First, uint Last)[] Ranges = [(0x0003, 0x0003), (0x0016, 0x0017), (Destroy, 0x8003), (0x8017, Uncloaked)];
}

/// <summary>The Windows calls behind <see cref="WindowsAppWindows"/>, so its decisions can be tested.</summary>
internal interface IAppWindowNative
{
    /// <summary>The windows with a place on the taskbar, the one in front first.</summary>
    IReadOnlyList<nint> Windows();

    /// <summary>The window in front, or the one that owns it.</summary>
    nint Front();

    bool Exists(nint window);

    /// <summary>False for a part of a window. One that is gone cannot be asked and counts.</summary>
    bool IsTopLevel(nint window, bool gone);

    bool IsMinimized(nint window);

    string Title(nint window);

    uint ProcessOf(nint window);

    string? App(nint window, uint process);

    void ToFront(nint window);

    bool Restore(nint window);

    bool Minimize(nint window);

    bool AskToClose(nint window);

    nint Hook(uint first, uint last, WinEventCallback callback);

    void Unhook(nint hook);
}

internal sealed class User32AppWindows : IAppWindowNative
{
    private readonly AppsFolder _folder = new();

    public IReadOnlyList<nint> Windows()
    {
        List<nint> windows = [];
        DockNative.EnumWindows((window, _) =>
        {
            if (BelongsInADock(window))
                windows.Add(window);
            return true;
        }, 0);
        return windows;
    }

    public nint Front()
    {
        var front = DockNative.GetForegroundWindow();
        return front == 0 ? 0 : DockNative.GetAncestor(front, DockNative.GaRootOwner);
    }

    public bool Exists(nint window) => DockNative.IsWindow(window);

    public bool IsTopLevel(nint window, bool gone) => gone || DockNative.GetAncestor(window, 2) == window;

    public bool IsMinimized(nint window) => DockNative.IsIconic(window);

    public string Title(nint window) => DockNative.TitleOf(window);

    public uint ProcessOf(nint window)
    {
        _ = DockNative.GetWindowThreadProcessId(window, out var process);
        return process;
    }

    public string? App(nint window, uint process)
    {
        return Key(DockNative.AppIdOf(window) ?? DockNative.PackagedAppId(process), () => DockNative.PathOf(process), _folder);
    }

    /// <summary>
    /// Some apps give their windows an ID of their own that Windows knows no app by, such as one for each profile of a browser. Such an ID has neither a name
    /// nor a picture and cannot be opened, so the program behind the window counts.
    /// </summary>
    internal static string? Key(string? id, Func<string?> program, AppsFolder folder)
    {
        if (id is not null && folder.Knows(id))
            return id;
        var path = program();
        // The frame around a Store app that has not said yet which one.
        return path is null || path.EndsWith("\\ApplicationFrameHost.exe", StringComparison.OrdinalIgnoreCase) ? id : folder.KeyOf(path);
    }

    public void ToFront(nint window)
    {
        // A question the app has open belongs in front of its window.
        var popup = DockNative.GetLastActivePopup(window);
        DockNative.SetForegroundWindow(popup != 0 && DockNative.IsWindowVisible(popup) ? popup : window);
    }

    public bool Restore(nint window) => Show(window, DockNative.SwRestore);

    public bool Minimize(nint window) => Show(window, DockNative.SwMinimize);

    public bool AskToClose(nint window) => DockNative.PostMessage(window, DockNative.WmClose, 0, 0);

    public nint Hook(uint first, uint last, WinEventCallback callback) => SetWinEventHook(first, last, 0, callback, 0, 0, 0);

    public void Unhook(nint hook) => UnhookWinEvent(hook);

    // The rule of the taskbar: visible, not hidden by Windows (another desktop, a suspended Store app), and no tool window or owned window unless it asks
    // for a button.
    private static bool BelongsInADock(nint window)
    {
        if (!DockNative.IsWindowVisible(window) || DockNative.GetWindowTextLength(window) == 0)
            return false;
        var style = (long)DockNative.GetWindowLongPtr(window, DockNative.GwlExStyle);
        var asks = (style & DockNative.WsExAppWindow) != 0;
        if (!asks && ((style & (DockNative.WsExToolWindow | DockNative.WsExNoActivate)) != 0 || DockNative.GetWindow(window, DockNative.GwOwner) != 0))
            return false;
        return !DockNative.IsCloaked(window);
    }

    // The result of ShowWindowAsync says only whether the request was sent; a refusal leaves an error.
    private static bool Show(nint window, int how) =>
        DockNative.ShowWindowAsync(window, how) || Marshal.GetLastPInvokeError() != DockNative.ErrorAccessDenied;

    [DllImport("user32.dll")]
    private static extern nint SetWinEventHook(uint first, uint last, nint module, WinEventCallback callback, uint process, uint thread, uint flags);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool UnhookWinEvent(nint hook);
}
