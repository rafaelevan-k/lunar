namespace Lunar.Application.Abstractions.System;

/// <summary>Whitelist of Windows Settings pages the app may open; callers never supply a URI.</summary>
public enum SettingsPage
{
    Wifi,
    Bluetooth,
    DateAndTime,

    /// <summary>Windows Settings &gt; Display, the fallback when a display's brightness cannot be changed from Lunar (ADR-0021).</summary>
    Display,

    /// <summary>Windows Settings &gt; Privacy &gt; Microphone, the way out when Windows blocks the microphone (ADR-0022).</summary>
    Microphone,

    /// <summary>Windows Settings &gt; Notifications, the way out when Lunar cannot turn on Do Not Disturb (ADR-0023).</summary>
    Focus,

    /// <summary>Windows Settings &gt; System &gt; Power &amp; battery, behind the battery in the tray (ADR-0049).</summary>
    Power,

    /// <summary>Windows Settings &gt; System &gt; Sound, behind the volume in the tray (ADR-0050).</summary>
    Sound,

    /// <summary>Windows' own list of Wi-Fi networks, where a new one is joined (ADR-0050).</summary>
    AvailableNetworks,

    /// <summary>Windows Settings &gt; Privacy &amp; security &gt; Location: without it no app can see Wi-Fi networks (ADR-0050).</summary>
    Location
}
