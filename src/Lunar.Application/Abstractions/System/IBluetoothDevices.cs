using Lunar.Application.System.Models;
using Lunar.Domain.Shared;

namespace Lunar.Application.Abstractions.System;

/// <summary>
/// The paired Bluetooth devices that are connected now (ADR-0050). It starts no search and connects nothing, and no address or device id crosses this port.
/// Names are for the screen only: callers must never store or log them. Nothing runs before <see cref="Start"/> and after <see cref="Stop"/>.
/// </summary>
public interface IBluetoothDevices : IDisposable
{
    /// <summary>
    /// Begins listening; harmless when already started. A PC without Bluetooth is a success with no devices. Fails with <see cref="ErrorCode.Unsupported"/>
    /// when this Windows has no such API, <see cref="ErrorCode.IoFailure"/> when it refuses and <see cref="ErrorCode.InvalidInput"/> after disposal.
    /// </summary>
    Result Start();

    /// <summary>Ends listening and forgets the devices. It can be started again.</summary>
    void Stop();

    /// <summary>Every device that is connected, sound devices first. Raised after each change, one call at a time, on an arbitrary thread.</summary>
    event Action<IReadOnlyList<ConnectedDevice>>? Changed;
}
