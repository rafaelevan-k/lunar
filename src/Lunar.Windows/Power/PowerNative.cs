using System.Runtime.InteropServices;

namespace Lunar.Windows.Power;

/// <summary>What the power source needs from Windows; tests replace it, so no battery is needed.</summary>
internal interface IPowerNative
{
    /// <summary>Has <paramref name="changed"/> called at once and after every change of the charger or the charge. Zero when Windows refuses.</summary>
    nint Register(PowerCallback changed, Guid setting);

    void Unregister(nint registration);

    /// <summary>False when Windows does not answer.</summary>
    bool TryRead(out SystemPower power);
}

/// <summary>DEVICE_NOTIFY_CALLBACK_ROUTINE.</summary>
internal delegate uint PowerCallback(nint context, uint type, nint setting);

/// <summary>SYSTEM_POWER_STATUS.</summary>
[StructLayout(LayoutKind.Sequential)]
internal struct SystemPower
{
    public byte AcLineStatus; // 0 battery, 1 external power, 255 unknown
    public byte BatteryFlag; // 128 no battery, 255 unknown
    public byte BatteryLifePercent; // 255 unknown
    public byte SystemStatusFlag;
    public int BatteryLifeTime;
    public int BatteryFullLifeTime;
}

/// <summary><see cref="IPowerNative"/> over powrprof and kernel32. Read-only: no power setting is changed.</summary>
internal sealed class WindowsPowerNative : IPowerNative
{
    private const uint DeviceNotifyCallback = 2;

    public nint Register(PowerCallback changed, Guid setting)
    {
        // Windows copies both values during the call; the caller keeps the delegate alive until Unregister.
        var parameters = new SubscribeParameters { Callback = Marshal.GetFunctionPointerForDelegate(changed), Context = 0 };
        return PowerSettingRegisterNotification(ref setting, DeviceNotifyCallback, ref parameters, out var registration) == 0 ? registration : 0;
    }

    public void Unregister(nint registration) => _ = PowerSettingUnregisterNotification(registration);

    public bool TryRead(out SystemPower power) => GetSystemPowerStatus(out power);

    [StructLayout(LayoutKind.Sequential)]
    private struct SubscribeParameters
    {
        public nint Callback;
        public nint Context;
    }

    [DllImport("powrprof.dll", ExactSpelling = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern uint PowerSettingRegisterNotification(ref Guid setting, uint flags, ref SubscribeParameters recipient, out nint registration);

    [DllImport("powrprof.dll", ExactSpelling = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern uint PowerSettingUnregisterNotification(nint registration);

    [DllImport("kernel32.dll", ExactSpelling = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetSystemPowerStatus(out SystemPower power);
}
