using Lunar.Application.Abstractions.Diagnostics;
using Lunar.Application.Abstractions.System;

namespace Lunar.Application.Notices;

/// <summary>
/// Listens to the charger, the battery and Bluetooth while notices are on, and turns what happens into notices (ADR-0038). Off means that nothing
/// listens. A source that does not work is left out; the other one goes on. Thread-safe.
/// </summary>
public sealed class NoticeMonitor : IDisposable
{
    private readonly IPowerSource _power;
    private readonly IBluetoothConnections _bluetooth;
    private readonly IDiagnosticLog? _log;
    private readonly Lock _gate = new();
    private readonly PowerNotices _powerRules = new();
    private readonly BluetoothNotices _bluetoothRules;
    private bool _running;
    private bool _disposed;

    public NoticeMonitor(IPowerSource power, IBluetoothConnections bluetooth, TimeProvider time, IDiagnosticLog? log = null)
    {
        ArgumentNullException.ThrowIfNull(power);
        ArgumentNullException.ThrowIfNull(bluetooth);
        ArgumentNullException.ThrowIfNull(time);
        _power = power;
        _bluetooth = bluetooth;
        _log = log;
        _bluetoothRules = new BluetoothNotices(time);
        _power.Changed += OnPower;
        _bluetooth.Connected += OnConnected;
    }

    /// <summary>Something happened. Raised on an arbitrary thread; handlers must not throw.</summary>
    public event Action<Notice>? Raised;

    /// <summary>Starts or stops listening. Harmless when nothing changes.</summary>
    public void SetEnabled(bool enabled)
    {
        lock (_gate)
        {
            if (_disposed || _running == enabled)
                return;
            _running = enabled;
            _powerRules.Reset();
            _bluetoothRules.Reset();
        }

        // Outside the lock: a source may report at once, on this thread or another.
        if (!enabled)
        {
            _power.Stop();
            _bluetooth.Stop();
            return;
        }

        Check(_power.Start(), "notices.power.failed");
        Check(_bluetooth.Start(), "notices.bluetooth.failed");
    }

    /// <summary>This notice could not be shown. A low battery warns again at its next reading; anything else is over.</summary>
    public void NotShown(Notice notice)
    {
        ArgumentNullException.ThrowIfNull(notice);
        if (notice.Kind != NoticeKind.BatteryLow)
            return;
        lock (_gate)
            _powerRules.WarnAgain();
    }

    /// <summary>Stops listening. The two sources belong to whoever made them.</summary>
    public void Dispose()
    {
        lock (_gate)
        {
            if (_disposed)
                return;
            _disposed = true;
            _running = false;
        }

        _power.Changed -= OnPower;
        _bluetooth.Connected -= OnConnected;
        _power.Stop();
        _bluetooth.Stop();
    }

    private void OnPower(PowerReading reading) => Raise(() => _powerRules.Next(reading));

    private void OnConnected(string? name) => Raise(() => _bluetoothRules.Connected(name));

    private void Raise(Func<Notice?> rule)
    {
        Notice? notice;
        lock (_gate)
            notice = _running ? rule() : null;
        if (notice is not null)
            Raised?.Invoke(notice);
    }

    private void Check(Lunar.Domain.Shared.Result result, string eventId)
    {
        if (result.IsFailure)
            _log?.Write(new DiagnosticEvent(DiagnosticLevel.Warning, eventId, "Notices", "Start", result.Error!.Code));
    }
}
