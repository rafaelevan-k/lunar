using Lunar.Application.Abstractions.Diagnostics;
using Lunar.Application.Abstractions.System;
using Lunar.Application.System.Models;
using Lunar.Domain.Shared;

namespace Lunar.Windows.Bluetooth;

/// <summary>
/// <see cref="IBluetoothDevices"/> over Windows' device watchers (ADR-0050). The battery is read when something connects, again a little later because
/// Windows learns it late, and then once a minute for as long as anything is connected. A failure is logged without anything about a device.
/// </summary>
public sealed class WindowsBluetoothDevices : IBluetoothDevices
{
    internal static readonly TimeSpan[] AfterAChange = [TimeSpan.Zero, TimeSpan.FromSeconds(3), TimeSpan.FromSeconds(8)];
    internal static readonly TimeSpan Later = TimeSpan.FromMinutes(1);

    private readonly Func<IDeviceBackend> _create;
    private readonly TimeProvider _time;
    private readonly IDiagnosticLog? _log;
    private readonly Lock _gate = new();
    private readonly Lock _telling = new();
    private Session? _session;
    private bool _disposed;

    public WindowsBluetoothDevices(IDiagnosticLog? log = null)
        : this(() => new WinRtDeviceBackend(), TimeProvider.System, log)
    {
    }

    internal WindowsBluetoothDevices(Func<IDeviceBackend> create, TimeProvider time, IDiagnosticLog? log = null)
    {
        _create = create;
        _time = time;
        _log = log;
    }

    public event Action<IReadOnlyList<ConnectedDevice>>? Changed;

    public Result Start()
    {
        lock (_gate)
        {
            if (_disposed)
                return Result.Failure(new OperationError(ErrorCode.InvalidInput, "The list of Bluetooth devices is closed."));
            if (_session is not null)
                return Result.Success();
            Session? session = null;
            try
            {
                session = new Session(this, _create());
                _session = session;
                session.Start();
                return Result.Success();
            }
            catch (Exception ex) when (ex is not OutOfMemoryException)
            {
                _session = null;
                session?.Dispose();
                Log("Start", ex);
                return ex is TypeLoadException or PlatformNotSupportedException or NotSupportedException or FileNotFoundException or DllNotFoundException
                    ? Result.Failure(new OperationError(ErrorCode.Unsupported, "This Windows does not report Bluetooth devices."))
                    : Result.Failure(new OperationError(ErrorCode.IoFailure, "Lunar could not follow Bluetooth devices."));
            }
        }
    }

    public void Stop()
    {
        Session? session;
        lock (_gate)
        {
            session = _session;
            _session = null;
        }

        session?.Dispose();
    }

    public void Dispose()
    {
        lock (_gate)
            _disposed = true;
        Stop();
    }

    private void Log(string operation, Exception ex) =>
        _log?.Write(new DiagnosticEvent(DiagnosticLevel.Warning, "bluetooth.devices.failed", "Bluetooth", operation, ErrorCode.IoFailure, ExceptionType: ex.GetType()));

    // From a start to its stop. What an old one still has to say is not told any more.
    private sealed class Session(WindowsBluetoothDevices owner, IDeviceBackend backend) : IDisposable
    {
        private readonly CancellationTokenSource _ended = new();
        private readonly SemaphoreSlim _reading = new(1, 1);
        private IReadOnlyDictionary<Guid, int> _batteries = new Dictionary<Guid, int>();
        private IReadOnlyList<ConnectedDevice> _told = [];
        private ITimer? _timer;
        private int _step;

        public void Start()
        {
            _timer = owner._time.CreateTimer(_ => _ = ReadAsync(), null, Timeout.InfiniteTimeSpan, Timeout.InfiniteTimeSpan);
            backend.Start(OnChanged);
        }

        public void Dispose()
        {
            _ended.Cancel();
            _timer?.Dispose();
            try
            {
                backend.Dispose();
            }
            catch (Exception ex) when (ex is not OutOfMemoryException)
            {
                owner.Log("Stop", ex);
            }
        }

        private void OnChanged()
        {
            Tell();
            Volatile.Write(ref _step, 0);
            Schedule();
        }

        private void Schedule()
        {
            if (_ended.IsCancellationRequested || backend.Connected.Count == 0)
                return; // nothing to read for
            var step = Interlocked.Increment(ref _step) - 1;
            _timer?.Change(step < AfterAChange.Length ? AfterAChange[step] : Later, Timeout.InfiniteTimeSpan);
        }

        private async Task ReadAsync()
        {
            if (!await _reading.WaitAsync(0).ConfigureAwait(false))
                return;
            try
            {
                _batteries = await backend.ReadBatteriesAsync(_ended.Token).ConfigureAwait(false);
                Tell();
            }
            catch (Exception ex) when (ex is not OutOfMemoryException)
            {
                if (!_ended.IsCancellationRequested)
                    owner.Log("ReadBattery", ex);
            }
            finally
            {
                _reading.Release();
            }

            Schedule();
        }

        private void Tell()
        {
            lock (owner._telling)
            {
                if (_ended.IsCancellationRequested)
                    return;
                var now = List();
                if (now.SequenceEqual(_told))
                    return;
                _told = now;
                try
                {
                    owner.Changed?.Invoke(now);
                }
                catch (Exception ex) when (ex is not OutOfMemoryException)
                {
                    owner.Log("Notify", ex);
                }
            }
        }

        // A device with a classic and a low-energy part is one device.
        private List<ConnectedDevice> List() => [.. backend.Connected
            .GroupBy(device => device.Container == Guid.Empty ? device.Key : device.Container.ToString())
            .Select(parts => new ConnectedDevice(
                parts.Select(part => part.Name).FirstOrDefault(name => name is not null),
                parts.Select(DeviceKinds.Of).Min(),
                _batteries.TryGetValue(parts.First().Container, out var percent) ? percent : null))
            .OrderBy(device => device.Kind).ThenBy(device => device.Name, StringComparer.CurrentCulture)];
    }
}
