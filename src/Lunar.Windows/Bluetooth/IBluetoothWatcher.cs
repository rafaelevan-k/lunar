namespace Lunar.Windows.Bluetooth;

/// <summary>One listening period for connected classic Bluetooth devices; tests replace it. A new one is made for every start.</summary>
internal interface IBluetoothWatcher : IDisposable
{
    /// <summary>Starts. Throws what Windows throws.</summary>
    void Start(Action<string?> connected);
}
