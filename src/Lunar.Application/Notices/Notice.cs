namespace Lunar.Application.Notices;

/// <summary>What a short notice in the closed island is about (ADR-0038).</summary>
public enum NoticeKind
{
    ChargerConnected,
    BatteryLow,
    BluetoothConnected,
    ConversionFinished,
    ConversionFailed,
    Volume,
    Brightness
}

/// <summary>One short notice. It lives for seconds and is never stored or logged.</summary>
/// <param name="Percent">A charge or a level, 0 to 100.</param>
/// <param name="Name">The Bluetooth device's name, for the screen only.</param>
/// <param name="Muted">The volume is muted.</param>
/// <param name="Count">How many files.</param>
public sealed record Notice(NoticeKind Kind, int? Percent = null, string? Name = null, bool Muted = false, int? Count = null)
{
    // A record prints its values; a name must not reach a log that way.
    public override string ToString() => Kind.ToString();
}
