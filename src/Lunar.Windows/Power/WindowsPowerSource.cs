using Lunar.Application.Abstractions.Diagnostics;
using Lunar.Application.Abstractions.System;
using Lunar.Domain.Shared;

namespace Lunar.Windows.Power;

/// <summary>
/// <see cref="IPowerSource"/> over Windows' power-setting notifications (ADR-0038): no polling, no window and no thread of its own. Windows calls once
/// when it is asked and then after every change of the charger or the charge; the values are read from the system's power status.
/// </summary>
public sealed class WindowsPowerSource : IPowerSource
{
    // GUID_ACDC_POWER_SOURCE and GUID_BATTERY_PERCENTAGE_REMAINING.
    private static readonly Guid[] Settings = [new("5d3e9a59-e9d5-4b00-a6bd-ff34ff516548"), new("a7ad8041-b45a-4cae-87a3-eecbb468a9e1")];

    private readonly IPowerNative _native;
    private readonly IDiagnosticLog? _log;
    private readonly PowerCallback _callback; // kept alive while Windows holds it
    private readonly Lock _gate = new(); // the registrations
    private readonly Lock _raising = new(); // one reading at a time
    private nint[] _registrations = [];
    private PowerReading? _last;
    private volatile bool _listening;
    private bool _disposed;

    public WindowsPowerSource(IDiagnosticLog? log = null)
        : this(new WindowsPowerNative(), log)
    {
    }

    internal WindowsPowerSource(IPowerNative native, IDiagnosticLog? log = null)
    {
        _native = native;
        _log = log;
        _callback = OnPower;
    }

    public event Action<PowerReading>? Changed;

    public Result Start()
    {
        lock (_gate)
        {
            if (_disposed)
                return Result.Failure(new OperationError(ErrorCode.InvalidInput, "The power source is closed."));
            if (_listening)
                return Result.Success();

            lock (_raising)
                _last = null;
            _listening = true;
            _registrations = [.. Settings.Select(setting => _native.Register(_callback, setting))];
            if (!_registrations.Contains(0))
                return Result.Success();
            StopLocked();
            return Result.Failure(new OperationError(ErrorCode.IoFailure, "Lunar could not follow the battery."));
        }
    }

    public void Stop()
    {
        lock (_gate)
            StopLocked();
    }

    public void Dispose()
    {
        lock (_gate)
        {
            _disposed = true;
            StopLocked();
        }
    }

    private void StopLocked()
    {
        _listening = false;
        foreach (var registration in _registrations)
        {
            if (registration != 0)
                _native.Unregister(registration);
        }

        _registrations = [];
    }

    private uint OnPower(nint context, uint type, nint setting)
    {
        try
        {
            // Not _gate: Windows may call from inside Register, and Unregister may wait for this call to end.
            lock (_raising)
            {
                if (_listening && Read() is { } now && now != _last)
                {
                    _last = now;
                    Changed?.Invoke(now);
                }
            }
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            _log?.Write(new DiagnosticEvent(DiagnosticLevel.Error, "power.handler.failed", "Power", "Notify", ErrorCode.Unexpected, ExceptionType: ex.GetType()));
        }

        return 0;
    }

    private PowerReading? Read()
    {
        const byte NoBattery = 128;
        const byte Unknown = 255;
        if (!_native.TryRead(out var power) || power.AcLineStatus == Unknown || power.BatteryFlag == Unknown || (power.BatteryFlag & NoBattery) != 0 || power.BatteryLifePercent > 100)
            return null;
        return new PowerReading(power.AcLineStatus == 1, power.BatteryLifePercent);
    }
}
