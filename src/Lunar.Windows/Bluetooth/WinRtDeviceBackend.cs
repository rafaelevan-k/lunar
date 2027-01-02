using Windows.Devices.Bluetooth;
using Windows.Devices.Enumeration;

namespace Lunar.Windows.Bluetooth;

/// <summary>
/// The real backend (ADR-0050): a watcher for connected classic devices and one for connected low-energy devices, and the battery that Windows' own drivers
/// keep with each device. Nothing is asked of a device itself, so its battery is not used for it.
/// </summary>
internal sealed class WinRtDeviceBackend : IDeviceBackend
{
    private const string Container = "System.Devices.Aep.ContainerId";
    private const string Paired = "System.Devices.Aep.IsPaired";
    private const string Major = "System.Devices.Aep.Bluetooth.Cod.Major";
    private const string Minor = "System.Devices.Aep.Bluetooth.Cod.Minor";
    private const string Appearance = "System.Devices.Aep.Bluetooth.Le.Appearance";
    private const string Battery = "{104EA319-6EE2-4701-BD47-8DDBF425BBE5} 2"; // DEVPKEY_Bluetooth_Battery
    private const string NodeContainer = "System.Devices.ContainerId";

    private readonly Lock _gate = new();
    private readonly Dictionary<string, DeviceInformation> _devices = [];
    private readonly List<DeviceWatcher> _watchers = [];
    private Action? _changed;

    public IReadOnlyList<FoundDevice> Connected
    {
        get
        {
            lock (_gate)
                return [.. _devices.Values.Where(device => device.Properties.GetValueOrDefault(Paired) is true).Select(Read)];
        }
    }

    public void Start(Action changed)
    {
        _changed = changed;
        foreach (var selector in new[]
        {
            BluetoothDevice.GetDeviceSelectorFromConnectionStatus(BluetoothConnectionStatus.Connected),
            BluetoothLEDevice.GetDeviceSelectorFromConnectionStatus(BluetoothConnectionStatus.Connected)
        })
        {
            var watcher = DeviceInformation.CreateWatcher(selector, [Container, Paired, Major, Minor, Appearance], DeviceInformationKind.AssociationEndpoint);
            watcher.Added += OnAdded;
            watcher.Removed += OnRemoved;
            watcher.Updated += OnUpdated;
            _watchers.Add(watcher);
            watcher.Start();
        }
    }

    public async Task<IReadOnlyDictionary<Guid, int>> ReadBatteriesAsync(CancellationToken ct)
    {
        var nodes = await DeviceInformation.FindAllAsync("System.Devices.DeviceInstanceId:~<\"BTH\"", [Battery, NodeContainer], DeviceInformationKind.Device).AsTask(ct).ConfigureAwait(false);
        Dictionary<Guid, int> found = [];
        foreach (var node in nodes)
        {
            if (node.Properties.GetValueOrDefault(Battery) is byte percent and <= 100 && node.Properties.GetValueOrDefault(NodeContainer) is Guid container)
                found[container] = percent;
        }

        return found;
    }

    public void Dispose()
    {
        _changed = null;
        foreach (var watcher in _watchers)
        {
            watcher.Added -= OnAdded;
            watcher.Removed -= OnRemoved;
            watcher.Updated -= OnUpdated;
            if (watcher.Status is DeviceWatcherStatus.Started or DeviceWatcherStatus.EnumerationCompleted)
                watcher.Stop();
        }

        _watchers.Clear();
        lock (_gate)
            _devices.Clear();
    }

    private void OnAdded(DeviceWatcher sender, DeviceInformation device)
    {
        lock (_gate)
            _devices[device.Id] = device;
        _changed?.Invoke();
    }

    private void OnRemoved(DeviceWatcher sender, DeviceInformationUpdate update)
    {
        lock (_gate)
            _devices.Remove(update.Id);
        _changed?.Invoke();
    }

    private void OnUpdated(DeviceWatcher sender, DeviceInformationUpdate update)
    {
        lock (_gate)
        {
            if (!_devices.TryGetValue(update.Id, out var device))
                return;
            device.Update(update);
        }

        _changed?.Invoke();
    }

    private static FoundDevice Read(DeviceInformation device) => new(device.Id, device.Properties.GetValueOrDefault(Container) is Guid container ? container : Guid.Empty,
        string.IsNullOrWhiteSpace(device.Name) ? null : device.Name, Number(device, Major), Number(device, Minor), Number(device, Appearance));

    private static int Number(DeviceInformation device, string property) => device.Properties.GetValueOrDefault(property) is IConvertible value ? value.ToInt32(null) : 0;
}
