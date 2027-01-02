using Lunar.Application.Abstractions.Diagnostics;
using Lunar.Application.Abstractions.Shell;
using Lunar.Application.Shell.Models;
using Lunar.Domain.Shared;
using Lunar.Windows.Interop;
using Lunar.Windows.Shell;

namespace Lunar.Windows.Display;

/// <summary>
/// <see cref="IFullscreenMonitor"/> with out-of-context WinEvent hooks (ADR-0031): no polling and no code inside other
/// processes. One background thread owns the hooks. Changes of place and size are followed only for the thread of the window
/// in front, because Windows reports every mouse movement through the same event. Failures are logged with a fixed event
/// name and an error code; nothing about a window is logged.
/// </summary>
public sealed class WindowsFullscreenMonitor : IFullscreenMonitor
{
    private static readonly TimeSpan DefaultDebounce = TimeSpan.FromMilliseconds(150);
    private static readonly TimeSpan StartTimeout = TimeSpan.FromSeconds(2);

    private readonly IFullscreenNative _native;
    private readonly TimeSpan _debounce;
    private readonly IDiagnosticLog? _log;
    private readonly Lock _gate = new();
    private readonly Timer _timer;
    private Listener? _listener;
    private bool _disposed;

    public WindowsFullscreenMonitor(IDiagnosticLog? log = null)
        : this(new User32Fullscreen(), DefaultDebounce, log)
    {
    }

    internal WindowsFullscreenMonitor(IFullscreenNative native, TimeSpan debounce, IDiagnosticLog? log = null)
    {
        _native = native;
        _debounce = debounce;
        _log = log;
        _timer = new Timer(_ => RaiseChanged(), null, Timeout.InfiniteTimeSpan, Timeout.InfiniteTimeSpan);
    }

    public event Action? Changed;

    /// <summary>The listening thread, for tests that check nothing is left behind.</summary>
    internal Thread? ListenerThread { get; private set; }

    public Result Start()
    {
        lock (_gate)
        {
            if (_disposed)
                return Result.Failure(new OperationError(ErrorCode.InvalidInput, "The full-screen monitor is closed."));
            if (_listener is not null)
                return Result.Success();

            var listener = new Listener(this);
            ListenerThread = listener.Thread;
            if (!listener.WaitUntilReady(StartTimeout))
            {
                listener.Close();
                _log?.Write(new DiagnosticEvent(DiagnosticLevel.Warning, "display.fullscreen.listener.failed", "Display", "Start", ErrorCode.IoFailure));
                return Result.Failure(new OperationError(ErrorCode.IoFailure, "Lunar could not follow full-screen apps."));
            }

            _listener = listener;
            return Result.Success();
        }
    }

    public Result<bool> IsFullscreen(string displayId)
    {
        ArgumentNullException.ThrowIfNull(displayId);
        if (!_native.TryGetDisplay(displayId, out var display, out var workArea) || !_native.TryGetFrontWindow(out var window))
        {
            _log?.Write(new DiagnosticEvent(DiagnosticLevel.Warning, "display.fullscreen.failed", "Display", "IsFullscreen", ErrorCode.DeviceUnavailable));
            return Result.Failure<bool>(new OperationError(ErrorCode.DeviceUnavailable, "Lunar could not check for a full-screen app.", retryable: true));
        }

        return Result.Success(window is { } front && FullscreenRule.Fills(front, display, workArea));
    }

    public Result<bool> IsLowerEdgeTaken(string displayId)
    {
        ArgumentNullException.ThrowIfNull(displayId);
        if (_native.TryGetDisplay(displayId, out var display, out var workArea))
            return Result.Success(_native.AnyWindow(window => FullscreenRule.TakesLowerEdge(window, display, workArea)));
        _log?.Write(new DiagnosticEvent(DiagnosticLevel.Warning, "display.fullscreen.failed", "Display", "IsLowerEdgeTaken", ErrorCode.DeviceUnavailable));
        return Result.Failure<bool>(new OperationError(ErrorCode.DeviceUnavailable, "Lunar could not check for a maximized window.", retryable: true));
    }

    public void Dispose()
    {
        Listener? listener;
        lock (_gate)
        {
            if (_disposed)
                return;
            _disposed = true;
            listener = _listener;
            _listener = null;
            _timer.Dispose();
        }

        listener?.Close(); // the thread removes its hooks and ends by itself; never waited for
    }

    /// <summary>One WinEvent; internal so tests can feed bursts. Only a top-level window itself counts, not the pointer or a part of a window.</summary>
    internal void OnWindowEvent(uint winEvent, nint hwnd, int objectId, int childId)
    {
        if (hwnd == 0 || objectId != 0 || childId != 0)
            return;
        if (winEvent == FullscreenEvents.LocationChange && !_native.IsFront(hwnd))
            return;

        lock (_gate)
        {
            if (!_disposed)
                _timer.Change(_debounce, Timeout.InfiniteTimeSpan);
        }
    }

    private void RaiseChanged()
    {
        lock (_gate)
        {
            if (_disposed)
                return;
        }

        try
        {
            Changed?.Invoke();
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            _log?.Write(new DiagnosticEvent(DiagnosticLevel.Error, "display.fullscreen.handler.failed", "Display", "Notify", ErrorCode.Unexpected, ExceptionType: ex.GetType()));
        }
    }

    /// <summary>The thread that owns the hooks. Windows delivers out-of-context events through its message loop.</summary>
    private sealed class Listener
    {
        private readonly WindowsFullscreenMonitor _owner;
        private readonly TaskCompletionSource<bool> _ready = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private readonly List<nint> _hooks = [];
        private readonly WinEventCallback _callback; // kept alive while the hooks exist
        private nint _placeHook;
        private uint _followedThread;
        private uint _threadId;
        private volatile bool _closed;

        public Listener(WindowsFullscreenMonitor owner)
        {
            _owner = owner;
            _callback = OnEvent;
            Thread = new Thread(Run) { IsBackground = true, Name = "Lunar.FullscreenMonitor" };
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
            var native = _owner._native;
            try
            {
                _threadId = FullscreenEvents.PrepareCurrentThread();
                _hooks.Add(native.Hook(FullscreenEvents.Foreground, FullscreenEvents.Foreground, 0, _callback));
                _hooks.Add(native.Hook(FullscreenEvents.MoveSizeEnd, FullscreenEvents.MoveSizeEnd, 0, _callback));
                _hooks.Add(native.Hook(FullscreenEvents.MinimizeStart, FullscreenEvents.MinimizeEnd, 0, _callback));
                var installed = !_hooks.Contains(0);
                if (installed)
                    FollowFront();
                _ready.TrySetResult(installed);
                if (!installed || _closed)
                    return;

                while (NativeMethods.GetMessage(out var message, IntPtr.Zero, 0, 0) > 0)
                    NativeMethods.DispatchMessage(ref message);
            }
            finally
            {
                foreach (var hook in _hooks.Append(_placeHook))
                {
                    if (hook != 0)
                        native.Unhook(hook);
                }

                _ready.TrySetResult(false);
                GC.KeepAlive(this);
            }
        }

        private void OnEvent(nint hook, uint winEvent, nint hwnd, int objectId, int childId, uint thread, uint time)
        {
            if (_closed)
                return;
            if (winEvent == FullscreenEvents.Foreground)
                FollowFront();
            _owner.OnWindowEvent(winEvent, hwnd, objectId, childId);
        }

        // F11 changes the size of a window that already is in front, so its thread is followed as well. Without this hook the
        // other events still work.
        private void FollowFront()
        {
            var thread = _owner._native.FrontThread();
            if (thread == _followedThread)
                return;
            if (_placeHook != 0)
                _owner._native.Unhook(_placeHook);
            _followedThread = thread;
            _placeHook = thread == 0 ? 0 : _owner._native.Hook(FullscreenEvents.LocationChange, FullscreenEvents.LocationChange, thread, _callback);
        }
    }
}
