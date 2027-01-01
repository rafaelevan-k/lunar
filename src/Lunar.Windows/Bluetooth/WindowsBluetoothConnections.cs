using Lunar.Application.Abstractions.Diagnostics;
using Lunar.Application.Abstractions.System;
using Lunar.Domain.Shared;

namespace Lunar.Windows.Bluetooth;

/// <summary>
/// <see cref="IBluetoothConnections"/> over the Windows device watcher (ADR-0038). Nothing exists before the first start or after a stop. A failure is
/// logged with a fixed event name and the exception's type; a device's name is never logged.
/// </summary>
public sealed class WindowsBluetoothConnections : IBluetoothConnections
{
    private readonly Func<IBluetoothWatcher> _create;
    private readonly IDiagnosticLog? _log;
    private readonly Lock _gate = new();
    private IBluetoothWatcher? _watcher;
    private bool _disposed;

    public WindowsBluetoothConnections(IDiagnosticLog? log = null)
        : this(() => new WinRtBluetoothWatcher(), log)
    {
    }

    internal WindowsBluetoothConnections(Func<IBluetoothWatcher> create, IDiagnosticLog? log = null)
    {
        _create = create;
        _log = log;
    }

    public event Action<string?>? Connected;

    public Result Start()
    {
        lock (_gate)
        {
            if (_disposed)
                return Result.Failure(new OperationError(ErrorCode.InvalidInput, "The Bluetooth listener is closed."));
            if (_watcher is not null)
                return Result.Success();

            IBluetoothWatcher? watcher = null;
            try
            {
                watcher = _create();
                _watcher = watcher;
                watcher.Start(OnConnected);
                return Result.Success();
            }
            catch (Exception ex) when (ex is not OutOfMemoryException)
            {
                _watcher = null;
                Release(watcher);
                Log(DiagnosticLevel.Warning, "bluetooth.connections.failed", "Start", ex);
                return ex is TypeLoadException or PlatformNotSupportedException or NotSupportedException or FileNotFoundException or DllNotFoundException
                    ? Result.Failure(new OperationError(ErrorCode.Unsupported, "This Windows does not report Bluetooth devices."))
                    : Result.Failure(new OperationError(ErrorCode.IoFailure, "Lunar could not follow Bluetooth devices."));
            }
        }
    }

    public void Stop()
    {
        IBluetoothWatcher? watcher;
        lock (_gate)
        {
            watcher = _watcher;
            _watcher = null;
        }

        Release(watcher);
    }

    public void Dispose()
    {
        lock (_gate)
            _disposed = true;
        Stop();
    }

    private void Release(IBluetoothWatcher? watcher)
    {
        try
        {
            watcher?.Dispose();
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            Log(DiagnosticLevel.Warning, "bluetooth.connections.failed", "Stop", ex);
        }
    }

    private void OnConnected(string? name)
    {
        try
        {
            Connected?.Invoke(name);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            Log(DiagnosticLevel.Error, "bluetooth.connections.handler.failed", "Notify", ex);
        }
    }

    private void Log(DiagnosticLevel level, string eventId, string operation, Exception ex) =>
        _log?.Write(new DiagnosticEvent(level, eventId, "Bluetooth", operation, ErrorCode.IoFailure, ExceptionType: ex.GetType()));
}
