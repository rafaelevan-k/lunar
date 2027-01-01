using Lunar.Domain.Shared;

namespace Lunar.Application.Abstractions.System;

/// <summary>
/// Classic Bluetooth devices (headphones, speakers, controllers) that connect while Lunar listens (ADR-0038). It starts no search, pairs and
/// connects nothing, and no address or device id crosses this port. The name is for the screen only: callers must never store or log it.
/// </summary>
public interface IBluetoothConnections : IDisposable
{
    /// <summary>
    /// Begins listening; harmless when already started. Devices that are connected already are not reported. Fails with
    /// <see cref="ErrorCode.Unsupported"/> when this Windows has no such API, <see cref="ErrorCode.IoFailure"/> when it refuses and
    /// <see cref="ErrorCode.InvalidInput"/> after disposal. A PC without Bluetooth is a success that never raises <see cref="Connected"/>.
    /// </summary>
    Result Start();

    /// <summary>Ends listening; no event is raised afterwards, except one that is already running. It can be started again.</summary>
    void Stop();

    /// <summary>A device connected, with the name Windows shows for it, or null when it has none. Raised on an arbitrary thread; a throwing handler is isolated.</summary>
    event Action<string?>? Connected;
}
