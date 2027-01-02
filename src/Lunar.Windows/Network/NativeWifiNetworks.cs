using Lunar.Application.Abstractions.Diagnostics;
using Lunar.Application.Abstractions.System;
using Lunar.Application.System.Models;
using Lunar.Domain.Shared;

namespace Lunar.Windows.Network;

/// <summary><see cref="IWifiNetworks"/> over Native Wi-Fi (ADR-0050). It keeps nothing between calls, and a failure is logged without a name.</summary>
public sealed class NativeWifiNetworks : IWifiNetworks
{
    private const int RadioOff = unchecked((int)0x80342002); // ERROR_NDIS_DOT11_POWER_STATE_INVALID
    private static readonly TimeSpan JoinStep = TimeSpan.FromMilliseconds(500);
    private const int JoinSteps = 40; // 20 seconds

    private readonly IWlanNetworkBackend _backend;
    private readonly IDiagnosticLog? _log;
    private readonly Func<TimeSpan, CancellationToken, Task> _wait;

    public NativeWifiNetworks(IDiagnosticLog? log = null)
        : this(new NativeWlanNetworkBackend(), Task.Delay, log)
    {
    }

    internal NativeWifiNetworks(IWlanNetworkBackend backend, Func<TimeSpan, CancellationToken, Task> wait, IDiagnosticLog? log = null)
    {
        _backend = backend;
        _wait = wait;
        _log = log;
    }

    public Task<Result<IReadOnlyList<WifiNetwork>>> ReadAsync(CancellationToken ct) => Run("Read", () =>
        _backend.Read() is { } found ? Result.Success(Merge(found)) : Result.Failure<IReadOnlyList<WifiNetwork>>(NoAdapter), Result.Failure<IReadOnlyList<WifiNetwork>>, ct);

    public Task<Result> ScanAsync(CancellationToken ct) => Run("Scan", () =>
    {
        _backend.Scan();
        return Result.Success();
    }, Result.Failure, ct);

    public async Task<Result> JoinAsync(string name, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(name);
        var asked = await Run("Join", () =>
        {
            if (_backend.Read() is not { } found)
                return Result.Failure(NoAdapter);
            if (found.Where(network => network.Name == name && network.Profile.Length > 0).MaxBy(network => network.Signal) is not { } known)
                return Result.Failure(new OperationError(ErrorCode.InvalidInput, "Windows has nothing saved for that network."));
            if (!known.IsConnected)
                _backend.Join(known);
            return Result.Success();
        }, Result.Failure, ct).ConfigureAwait(false);
        if (asked.IsFailure)
            return asked;
        for (var step = 0; step < JoinSteps; step++)
        {
            var now = await ReadAsync(ct).ConfigureAwait(false);
            if (now.IsCancelled)
                return Result.Cancelled();
            if (now.IsSuccess && now.Value.Any(network => network.IsConnected && network.Name == name))
                return Result.Success();
            try
            {
                await _wait(JoinStep, ct).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                return Result.Cancelled();
            }
        }

        return Result.Failure(new OperationError(ErrorCode.Timeout, "The network did not connect.", retryable: true));
    }

    private static OperationError NoAdapter => new(ErrorCode.Unsupported, "This PC has no Wi-Fi adapter.");

    // One line for each name. A network without a name does not say so, and there is nothing to show of it.
    private static IReadOnlyList<WifiNetwork> Merge(IReadOnlyList<WlanNetwork> found) => [.. found
        .Where(network => !string.IsNullOrWhiteSpace(network.Name) && !network.Name.Any(char.IsControl))
        .GroupBy(network => network.Name, StringComparer.Ordinal)
        .Select(same => new WifiNetwork(same.Key, Math.Clamp(same.Max(n => n.Signal), 0, 100), same.Any(n => n.IsSecured), same.Any(n => n.IsConnected), same.Any(n => n.Profile.Length > 0)))
        .OrderByDescending(network => network.IsConnected).ThenByDescending(network => network.Signal).ThenBy(network => network.Name, StringComparer.CurrentCulture)];

    private async Task<T> Run<T>(string operation, Func<T> work, Func<OperationError, T> fail, CancellationToken ct)
    {
        if (ct.IsCancellationRequested)
            return fail(new OperationError(ErrorCode.Cancelled, "Cancelled."));
        try
        {
            return await Task.Run(work, CancellationToken.None).ConfigureAwait(false); // a call to Windows cannot be taken back
        }
        catch (WlanException ex)
        {
            var code = ex.Code == RadioOff ? ErrorCode.DeviceUnavailable : ex.Failure switch
            {
                WlanFailure.AccessDenied => ErrorCode.AccessDenied,
                WlanFailure.NotSupported => ErrorCode.Unsupported,
                WlanFailure.ServiceUnavailable => ErrorCode.DeviceUnavailable,
                _ => ErrorCode.IoFailure
            };
            if (code == ErrorCode.IoFailure)
                _log?.Write(new DiagnosticEvent(DiagnosticLevel.Warning, "wifi.networks.failed", "Network", operation, code, ExceptionType: ex.GetType()));
            return fail(new OperationError(code, "Windows did not answer about Wi-Fi networks.", retryable: true));
        }
    }
}
