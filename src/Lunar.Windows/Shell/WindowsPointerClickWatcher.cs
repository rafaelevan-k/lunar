using System.Runtime.InteropServices;
using Lunar.Application.Abstractions.Diagnostics;
using Lunar.Application.Abstractions.Shell;
using Lunar.Application.Shell.Models;
using Lunar.Domain.Shared;
using Lunar.Windows.Interop;

namespace Lunar.Windows.Shell;

/// <summary>
/// <see cref="IPointerClickWatcher"/> with Raw Input (<c>RIDEV_INPUTSINK</c>, ADR-0030). Raw Input is a copy of the
/// input, so a slow moment in Lunar never slows the mouse. The reports go to a message-only window on one background
/// thread that lives only between <see cref="Start"/> and <see cref="Stop"/>. Only the mouse is registered. Failures are
/// logged with a fixed event name and error code; nothing about a click is logged.
/// </summary>
public sealed class WindowsPointerClickWatcher : IPointerClickWatcher
{
    private static readonly TimeSpan StartTimeout = TimeSpan.FromSeconds(2);

    private readonly IRawMouseRegistration _registration;
    private readonly IDiagnosticLog? _log;
    private readonly Lock _gate = new();
    private Worker? _worker;
    private bool _disposed;

    public WindowsPointerClickWatcher(IDiagnosticLog? log = null)
        : this(new User32RawMouseRegistration(), log)
    {
    }

    internal WindowsPointerClickWatcher(IRawMouseRegistration registration, IDiagnosticLog? log = null)
    {
        _registration = registration;
        _log = log;
    }

    public event Action<PointerClick>? Clicked;

    /// <summary>The thread of the current or latest run, for tests that check nothing is left behind.</summary>
    internal Thread? ListenerThread { get; private set; }

    public Result Start()
    {
        lock (_gate)
        {
            if (_disposed)
                return Result.Failure(new OperationError(ErrorCode.InvalidInput, "The click watcher is closed."));
            if (_worker is not null)
                return Result.Success();

            var worker = new Worker(this);
            ListenerThread = worker.Thread;
            var window = worker.WaitForWindow(StartTimeout);
            if (window == IntPtr.Zero || !_registration.Register(window))
            {
                worker.Close();
                _log?.Write(new DiagnosticEvent(DiagnosticLevel.Warning, "pointer.watch.failed", "Shell", "Start", ErrorCode.IoFailure));
                return Result.Failure(new OperationError(ErrorCode.IoFailure, "Lunar could not watch for clicks outside the island."));
            }

            _worker = worker;
            return Result.Success();
        }
    }

    public void Stop()
    {
        lock (_gate)
        {
            if (_worker is not { } worker)
                return;

            // Raw Input has one registration per process, so it is removed here, before a later Start can make a new one,
            // and never by the ending thread, which could remove the new one.
            _worker = null;
            _registration.Unregister();
            worker.Close();
        }
    }

    public void Dispose()
    {
        lock (_gate)
            _disposed = true;
        Stop();
    }

    // A click from a run that has been stopped is dropped.
    private void Raise(Worker source, PointerClick click)
    {
        if (ReferenceEquals(Volatile.Read(ref _worker), source))
            Publish(click);
    }

    /// <summary>Calls the handlers and isolates one that throws; internal so tests need no real click.</summary>
    internal void Publish(PointerClick click)
    {
        try
        {
            Clicked?.Invoke(click);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            _log?.Write(new DiagnosticEvent(DiagnosticLevel.Error, "pointer.handler.failed", "Shell", "Clicked", ErrorCode.Unexpected, ExceptionType: ex.GetType()));
        }
    }

    /// <summary>One run: a message-only window and its message loop on a background thread.</summary>
    private sealed class Worker
    {
        private readonly WindowsPointerClickWatcher _owner;
        private readonly TaskCompletionSource<IntPtr> _window = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private readonly PointerClickTracker _tracker = new(new User32PointerSurroundings());
        private readonly Action<PointerClick> _raise;
        private volatile bool _closed;

        public Worker(WindowsPointerClickWatcher owner)
        {
            _owner = owner;
            _raise = click => _owner.Raise(this, click);
            Thread = new Thread(Run) { IsBackground = true, Name = "Lunar.ClickWatcher" };
            Thread.Start();
        }

        public Thread Thread { get; }

        /// <summary>The window handle, or zero when it could not be made in time.</summary>
        public IntPtr WaitForWindow(TimeSpan timeout) => _window.Task.Wait(timeout) ? _window.Task.Result : IntPtr.Zero;

        /// <summary>Asks the thread to destroy its window and end. Never waits for it.</summary>
        public void Close()
        {
            _closed = true;
            if (_window.Task.IsCompletedSuccessfully && _window.Task.Result != IntPtr.Zero)
                NativeMethods.PostMessage(_window.Task.Result, NativeMethods.WM_CLOSE, IntPtr.Zero, IntPtr.Zero);
        }

        private void Run()
        {
            var className = "Lunar.ClickWatcher." + Guid.NewGuid().ToString("N");
            var instance = NativeMethods.GetModuleHandle(null);
            NativeMethods.WndProc wndProc = HandleMessage;
            var registered = false;
            try
            {
                // Every position below is then in physical pixels, whatever the host process declares.
                NativeMethods.SetThreadDpiAwarenessContext(NativeMethods.PerMonitorAwareV2);
                var windowClass = new NativeMethods.WndClassEx
                {
                    Size = Marshal.SizeOf<NativeMethods.WndClassEx>(),
                    WndProc = wndProc,
                    Instance = instance,
                    ClassName = className
                };
                registered = NativeMethods.RegisterClassEx(ref windowClass) != 0;
                var window = registered
                    ? NativeMethods.CreateWindowEx(0, className, null, 0, 0, 0, 0, 0, RawMouseNative.MessageOnlyParent, IntPtr.Zero, instance, IntPtr.Zero)
                    : IntPtr.Zero;
                _window.TrySetResult(window);
                if (window == IntPtr.Zero)
                    return;
                if (_closed) // Start gave up waiting before the window existed.
                    NativeMethods.DestroyWindow(window);

                while (NativeMethods.GetMessage(out var message, IntPtr.Zero, 0, 0) > 0)
                {
                    if (message.Message == RawMouseNative.WmInput && RawMouseNative.TryRead(message.LParam, out var report))
                        _tracker.Read(report, new PixelPoint(message.PtX, message.PtY), _raise);
                    NativeMethods.DispatchMessage(ref message); // DefWindowProc frees the report.
                }
            }
            finally
            {
                _window.TrySetResult(IntPtr.Zero);
                if (registered)
                    NativeMethods.UnregisterClass(className, instance);
                GC.KeepAlive(wndProc);
            }
        }

        private static IntPtr HandleMessage(IntPtr hwnd, uint message, IntPtr wParam, IntPtr lParam)
        {
            switch (message)
            {
                case NativeMethods.WM_CLOSE:
                    NativeMethods.DestroyWindow(hwnd);
                    return IntPtr.Zero;
                case NativeMethods.WM_DESTROY:
                    NativeMethods.PostQuitMessage(0);
                    return IntPtr.Zero;
                default:
                    return NativeMethods.DefWindowProc(hwnd, message, wParam, lParam);
            }
        }
    }
}

/// <summary>The process-wide Raw Input registration for the mouse; a seam so tests can refuse it.</summary>
internal interface IRawMouseRegistration
{
    bool Register(IntPtr window);

    void Unregister();
}

internal sealed class User32RawMouseRegistration : IRawMouseRegistration
{
    public bool Register(IntPtr window) => RawMouseNative.SetMouseSink(window);

    public void Unregister() => RawMouseNative.RemoveMouse();
}

internal sealed class User32PointerSurroundings : IPointerSurroundings
{
    public PixelRect Screen(bool wholeDesktop) => RawMouseNative.Screen(wholeDesktop);

    public bool IsOwnWindow(PixelPoint point) => RawMouseNative.IsOwnWindow(point);

    public (int X, int Y) DragThreshold(PixelPoint point) => RawMouseNative.DragThreshold(point);
}
