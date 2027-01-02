using System.Runtime.InteropServices;
using System.Text;

namespace Lunar.Windows.Network;

/// <summary>
/// The networks in reach through Native Wi-Fi (ADR-0050). Each call opens its own handle and closes it again, so nothing stays open while no panel asks.
/// It reads names, signals and whether Windows has saved a network; never a profile's contents, so no password can reach this process.
/// </summary>
internal sealed class NativeWlanNetworkBackend : IWlanNetworkBackend
{
    private const int InterfaceInfoSize = 532;
    private const int NetworkSize = 628; // WLAN_AVAILABLE_NETWORK
    private const int NameLengthOffset = 512;
    private const int NameOffset = 516;
    private const int SignalOffset = 604;
    private const int SecuredOffset = 608;
    private const int FlagsOffset = 620;
    private const int ConnectedFlag = 1;
    private const int MaxAdapters = 64;
    private const int MaxNetworks = 1000;

    public IReadOnlyList<WlanNetwork>? Read() => With(handle =>
    {
        var adapters = Adapters(handle);
        return adapters.Count == 0 ? null : adapters.SelectMany(adapter => Networks(handle, adapter)).ToList();
    });

    public void Scan() => With(handle =>
    {
        foreach (var adapter in Adapters(handle))
        {
            var id = adapter;
            Check(WlanScan(handle, ref id, 0, 0, 0), "WlanScan");
        }

        return true;
    });

    public void Join(WlanNetwork network) => With(handle =>
    {
        var profile = Marshal.StringToHGlobalUni(network.Profile);
        try
        {
            var how = new ConnectionParameters { Profile = profile, BssType = 3 }; // with the saved profile; any kind of network
            var adapter = network.Adapter;
            Check(WlanConnect(handle, ref adapter, ref how, 0), "WlanConnect");
            return true;
        }
        finally
        {
            Marshal.FreeHGlobal(profile);
        }
    });

    private static T With<T>(Func<nint, T> call)
    {
        nint handle = 0;
        try
        {
            Check(WlanOpenHandle(2, 0, out _, out handle), "WlanOpenHandle");
            return call(handle);
        }
        catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException)
        {
            throw new WlanException(WlanFailure.NotSupported, 0, "Native Wi-Fi is not available on this Windows.");
        }
        finally
        {
            if (handle != 0)
                _ = WlanCloseHandle(handle, 0);
        }
    }

    private static List<Guid> Adapters(nint handle)
    {
        nint list = 0;
        try
        {
            Check(WlanEnumInterfaces(handle, 0, out list), "WlanEnumInterfaces");
            var count = Math.Clamp(Marshal.ReadInt32(list), 0, MaxAdapters);
            return [.. Enumerable.Range(0, count).Select(i => Marshal.PtrToStructure<Guid>(list + 8 + (i * InterfaceInfoSize)))];
        }
        finally
        {
            if (list != 0)
                WlanFreeMemory(list);
        }
    }

    private static List<WlanNetwork> Networks(nint handle, Guid adapter)
    {
        nint list = 0;
        try
        {
            Check(WlanGetAvailableNetworkList(handle, ref adapter, 0, 0, out list), "WlanGetAvailableNetworkList");
            var count = Math.Clamp(Marshal.ReadInt32(list), 0, MaxNetworks);
            List<WlanNetwork> found = new(count);
            for (var i = 0; i < count; i++)
                found.Add(Network(adapter, list + 8 + (i * NetworkSize)));
            return found;
        }
        finally
        {
            if (list != 0)
                WlanFreeMemory(list);
        }
    }

    private static WlanNetwork Network(Guid adapter, nint entry)
    {
        var name = new byte[Math.Clamp(Marshal.ReadInt32(entry, NameLengthOffset), 0, 32)];
        Marshal.Copy(entry + NameOffset, name, 0, name.Length);
        return new WlanNetwork(adapter, Encoding.UTF8.GetString(name), Marshal.PtrToStringUni(entry, 256).Split('\0')[0], Marshal.ReadInt32(entry, SignalOffset),
            Marshal.ReadInt32(entry, SecuredOffset) != 0, (Marshal.ReadInt32(entry, FlagsOffset) & ConnectedFlag) != 0);
    }

    private static void Check(uint answer, string call)
    {
        if (answer != 0)
            throw new WlanException(NativeWlanBackend.Classify(answer), unchecked((int)answer), call + " failed (Win32 " + answer + ").");
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct ConnectionParameters
    {
        public int Mode; // 0: a saved profile
        public nint Profile;
        public nint Name;
        public nint Stations;
        public int BssType;
        public uint Flags;
    }

    [DllImport("wlanapi.dll")]
    private static extern uint WlanOpenHandle(uint version, nint reserved, out uint negotiated, out nint handle);

    [DllImport("wlanapi.dll")]
    private static extern uint WlanCloseHandle(nint handle, nint reserved);

    [DllImport("wlanapi.dll")]
    private static extern uint WlanEnumInterfaces(nint handle, nint reserved, out nint list);

    [DllImport("wlanapi.dll")]
    private static extern uint WlanGetAvailableNetworkList(nint handle, ref Guid adapter, uint flags, nint reserved, out nint list);

    [DllImport("wlanapi.dll")]
    private static extern uint WlanScan(nint handle, ref Guid adapter, nint name, nint data, nint reserved);

    [DllImport("wlanapi.dll")]
    private static extern uint WlanConnect(nint handle, ref Guid adapter, ref ConnectionParameters parameters, nint reserved);

    [DllImport("wlanapi.dll")]
    private static extern void WlanFreeMemory(nint memory);
}
