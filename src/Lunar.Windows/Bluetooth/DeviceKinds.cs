using Lunar.Application.System.Models;

namespace Lunar.Windows.Bluetooth;

/// <summary>What a device is, from the numbers of the Bluetooth standard that it reports: the class of a classic device, the appearance of a low-energy one.</summary>
internal static class DeviceKinds
{
    public static DeviceKind Of(FoundDevice device) => OfClass(device.Major, device.Minor) is var kind and not DeviceKind.Other ? kind : OfAppearance(device.Appearance);

    private static DeviceKind OfClass(int major, int minor) => major switch
    {
        1 => DeviceKind.Computer,
        2 => DeviceKind.Phone,
        4 => minor switch
        {
            1 or 2 or 6 => DeviceKind.Headphones, // headset, hands-free, headphones
            5 or 7 or 8 or 10 => DeviceKind.Speaker, // loudspeaker, portable, car, hi-fi
            _ => DeviceKind.Other
        },
        5 => (minor & 0x30, minor & 0x0F) switch
        {
            (0x10 or 0x30, _) => DeviceKind.Keyboard, // also one with a pointer
            (_, 1 or 2) => DeviceKind.Controller,
            (_, 7) => DeviceKind.Pen,
            (0x20, _) => DeviceKind.Mouse,
            _ => DeviceKind.Other
        },
        7 => minor == 1 ? DeviceKind.Watch : DeviceKind.Other,
        _ => DeviceKind.Other
    };

    private static DeviceKind OfAppearance(int appearance) => appearance switch
    {
        961 => DeviceKind.Keyboard,
        962 => DeviceKind.Mouse,
        963 or 964 => DeviceKind.Controller,
        967 => DeviceKind.Pen,
        _ => (appearance >> 6) switch
        {
            1 => DeviceKind.Phone,
            2 => DeviceKind.Computer,
            3 => DeviceKind.Watch,
            33 => DeviceKind.Speaker,
            37 => DeviceKind.Headphones,
            _ => DeviceKind.Other
        }
    };
}
