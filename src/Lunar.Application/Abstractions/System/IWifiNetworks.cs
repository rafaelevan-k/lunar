using Lunar.Application.System.Models;
using Lunar.Domain.Shared;

namespace Lunar.Application.Abstractions.System;

/// <summary>
/// The Wi-Fi networks in reach, for a panel that the user opened (ADR-0050). Nothing runs between calls. Names are for the screen only: callers must never
/// store or log them. A network that Windows does not know yet is not joined here, so no password ever reaches Lunar.
/// </summary>
public interface IWifiNetworks
{
    /// <summary>
    /// What Windows knows of now, the connected network first and then by signal. Fails with <see cref="ErrorCode.AccessDenied"/> when Windows does not let
    /// Lunar see networks (they tell where the PC is), <see cref="ErrorCode.DeviceUnavailable"/> when Wi-Fi is off, <see cref="ErrorCode.Unsupported"/>
    /// without an adapter and <see cref="ErrorCode.IoFailure"/> otherwise.
    /// </summary>
    Task<Result<IReadOnlyList<WifiNetwork>>> ReadAsync(CancellationToken ct);

    /// <summary>Asks Windows to look around. It returns at once; what is found is in the readings of the next seconds. The same failures as <see cref="ReadAsync"/>.</summary>
    Task<Result> ScanAsync(CancellationToken ct);

    /// <summary>
    /// Joins a network with what Windows has saved for it, and succeeds only when it is connected. Fails with <see cref="ErrorCode.InvalidInput"/> when
    /// Windows does not know it or it is out of reach, and with <see cref="ErrorCode.Timeout"/> when it does not connect.
    /// </summary>
    Task<Result> JoinAsync(string name, CancellationToken ct);
}
