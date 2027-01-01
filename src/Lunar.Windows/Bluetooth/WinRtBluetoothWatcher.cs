using Windows.Devices.Bluetooth;
using Windows.Devices.Enumeration;

namespace Lunar.Windows.Bluetooth;

/// <summary>
/// The real watcher (ADR-0038): Windows reports paired classic devices whose state becomes "connected". Only the display name is taken from a report;
/// the id, which holds the address, is not read. The devices Windows lists first are those connected already.
/// </summary>
internal sealed class WinRtBluetoothWatcher : IBluetoothWatcher
{
    private readonly Lock _gate = new();
    private DeviceWatcher? _watcher;
    private Action<string?>? _connected;
    private bool _listed;
    private bool _disposed;

    internal bool Listed => _listed;

    public void Start(Action<string?> connected)
    {
        var watcher = DeviceInformation.CreateWatcher(BluetoothDevice.GetDeviceSelectorFromConnectionStatus(BluetoothConnectionStatus.Connected));
        lock (_gate)
        {
            if (_disposed)
                return;
            _connected = connected;
            _watcher = watcher;
            watcher.Added += OnAdded; // Windows reports nothing after its first list unless Removed and Updated have handlers too
            watcher.Removed += OnOther;
            watcher.Updated += OnOther;
            watcher.EnumerationCompleted += OnListed;
            watcher.Start();
        }
    }

    public void Dispose()
    {
        DeviceWatcher? watcher;
        lock (_gate)
        {
            if (_disposed)
                return;
            _disposed = true;
            watcher = _watcher;
            _watcher = null;
            _connected = null;
        }

        if (watcher is null)
            return;
        watcher.Added -= OnAdded;
        watcher.Removed -= OnOther;
        watcher.Updated -= OnOther;
        watcher.EnumerationCompleted -= OnListed;
        if (watcher.Status is DeviceWatcherStatus.Started or DeviceWatcherStatus.EnumerationCompleted)
            watcher.Stop();
    }

    private void OnAdded(DeviceWatcher sender, DeviceInformation device)
    {
        Action<string?>? connected;
        lock (_gate)
            connected = _listed ? _connected : null;
        connected?.Invoke(device.Name);
    }

    private void OnOther(DeviceWatcher sender, DeviceInformationUpdate update)
    {
    }

    private void OnListed(DeviceWatcher sender, object args)
    {
        lock (_gate)
            _listed = true;
    }
}
