namespace Lunar.Windows.Network;

/// <summary>One entry of Windows' list. The same network can be there twice: with and without what Windows has saved for it.</summary>
/// <param name="Profile">The name under which Windows has saved it; empty when it has not.</param>
internal sealed record WlanNetwork(Guid Adapter, string Name, string Profile, int Signal, bool IsSecured, bool IsConnected);

/// <summary>What <see cref="NativeWifiNetworks"/> asks of Native Wi-Fi. Every call throws <see cref="WlanException"/> on failure.</summary>
internal interface IWlanNetworkBackend
{
    /// <summary>Null when there is no adapter.</summary>
    IReadOnlyList<WlanNetwork>? Read();

    void Scan();

    void Join(WlanNetwork network);
}
