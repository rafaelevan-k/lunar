namespace Lunar.Application.System.Models;

/// <summary>A connected Bluetooth device (ADR-0050).</summary>
/// <param name="Name">As Windows shows it; null when it has none. Never store or log it.</param>
/// <param name="BatteryPercent">0 to 100; null when Windows does not know it.</param>
public sealed record ConnectedDevice(string? Name, DeviceKind Kind, int? BatteryPercent)
{
    /// <summary>Without the name, so that it cannot get into a log by accident.</summary>
    public override string ToString() => $"{Kind} {BatteryPercent?.ToString(global::System.Globalization.CultureInfo.InvariantCulture) ?? "-"}";
}

/// <summary>What a Bluetooth device says it is. In the order in which they are shown: what is heard first.</summary>
public enum DeviceKind
{
    Headphones,
    Speaker,
    Controller,
    Keyboard,
    Mouse,
    Pen,
    Watch,
    Phone,
    Computer,
    Other
}
