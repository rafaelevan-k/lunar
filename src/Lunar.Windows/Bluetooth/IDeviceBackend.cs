namespace Lunar.Windows.Bluetooth;

/// <summary>One connected device as Windows reports it. The id is the container, which the parts of one physical device share.</summary>
internal sealed record FoundDevice(string Key, Guid Container, string? Name, int Major, int Minor, int Appearance);

/// <summary>What <see cref="WindowsBluetoothDevices"/> asks of Windows. Disposing it ends everything it started.</summary>
internal interface IDeviceBackend : IDisposable
{
    /// <param name="changed">A device connected, went or was renamed. On an arbitrary thread.</param>
    void Start(Action changed);

    /// <summary>What is connected now.</summary>
    IReadOnlyList<FoundDevice> Connected { get; }

    /// <summary>The battery of each device that has one, by container.</summary>
    Task<IReadOnlyDictionary<Guid, int>> ReadBatteriesAsync(CancellationToken ct);
}
