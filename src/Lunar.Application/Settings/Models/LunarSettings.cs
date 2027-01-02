using Lunar.Domain.Focus;

namespace Lunar.Application.Settings.Models;

/// <summary>Preferred colour theme; the System value follows Windows.</summary>
public enum ThemePreference
{
    System,
    Dark,
    Light
}

/// <summary>The island's outline (ADR-0027): the floating Pill, or the Notch attached to the top edge of the screen.</summary>
public enum IslandStyle
{
    Pill,
    Notch
}

/// <summary>What the island is made of (ADR-0049): black, or glass that shows what is behind it.</summary>
public enum IslandSurface
{
    Black,
    Glass
}

/// <summary>The corner of the display the floating tray is in (ADR-0049).</summary>
public enum TrayCorner
{
    LowerRight,
    UpperRight
}

/// <summary>When the island shows its eyes (ADR-0043).</summary>
public enum EyesVisibility
{
    /// <summary>While closed; the open island shows a soft line in their place.</summary>
    WhileClosed,
    Always,

    /// <summary>The plain look: the closed island is only its shape until something runs.</summary>
    Never
}

public sealed record IslandSettings
{
    public const string DefaultOpenShortcut = "Ctrl+Alt+L";

    /// <summary>The island is on. Off means no island window and nothing that works for it (ADR-0049). On by default.</summary>
    public bool Enabled { get; init; } = true;

    /// <summary>Display device name (<c>DisplayInfo.Id</c>); null means the primary display.</summary>
    public string? PreferredMonitorId { get; init; }

    public int TopOffsetDip { get; init; } = SettingsRules.DefaultTopOffsetDip;

    /// <summary>Hide the island while an app fills the display it is on, such as a film or a slide show (ADR-0031). On by default.</summary>
    public bool HideInFullscreen { get; init; } = true;

    /// <summary>A global shortcut opens and closes the island (ADR-0032). On by default.</summary>
    public bool OpenShortcutEnabled { get; init; } = true;

    /// <summary>That shortcut, such as "Ctrl+Alt+L".</summary>
    public string OpenShortcut { get; init; } = DefaultOpenShortcut;

    /// <summary>A click on a running activity opens a small card with only that activity instead of the whole panel (ADR-0036). On by default.</summary>
    public bool ActivityCard { get; init; } = true;

    /// <summary>The pages in the user's order, as names separated by commas (ADR-0041); null for the default order. See <c>PageLayout</c>.</summary>
    public string? Pages { get; init; }

    /// <summary>The hidden pages, in the same form; null when none is hidden.</summary>
    public string? HiddenPages { get; init; }

    /// <summary>The first-run introduction was shown or skipped (ADR-0039).</summary>
    public bool IntroductionSeen { get; init; }
}

public sealed record AppearanceSettings
{
    public ThemePreference Theme { get; init; } = ThemePreference.System;

    public bool ReduceMotion { get; init; }

    public bool EyeAnimationEnabled { get; init; } = true;

    public bool AutoCollapse { get; init; } = true;

    /// <summary>Pill (the default) or Notch (ADR-0027). Applies at once.</summary>
    public IslandStyle IslandStyle { get; init; } = IslandStyle.Pill;

    /// <summary>When the eyes are shown (ADR-0043). Applies at once.</summary>
    public EyesVisibility Eyes { get; init; } = EyesVisibility.WhileClosed;

    /// <summary>The open island takes the colour of the playing track's picture (ADR-0044). On by default.</summary>
    public bool MusicColors { get; init; } = true;

    /// <summary>Black (the default) or glass (ADR-0049). Applies at once.</summary>
    public IslandSurface IslandSurface { get; init; } = IslandSurface.Black;

    /// <summary>How clear the island's glass is, in percent: 0 is solid, 100 is clear. Only with <see cref="IslandSurface.Glass"/>.</summary>
    public int IslandTransparency { get; init; } = SettingsRules.DefaultTransparency;
}

public sealed record MediaSettings
{
    /// <summary>Opaque id of the preferred media app/session. Never a title, artist or history.</summary>
    public string? PreferredSessionId { get; init; }

    /// <summary>The collapsed island shows the playing track's thumbnail and sound bars instead of the eyes (ADR-0026). On by default.</summary>
    public bool ShowInPill { get; init; } = true;

    /// <summary>
    /// The user allowed looking up lyrics (ADR-0046). Off by default: until then no title, artist, album or length leaves this PC.
    /// </summary>
    public bool LyricsAllowed { get; init; }
}

public sealed record ConversionSettings
{
    /// <summary>Absolute local output folder, or null for the default. Never logged.</summary>
    public string? OutputDirectory { get; init; }
}

public sealed record PrivacySettings
{
    /// <summary>Opt-in verbose diagnostics (ADR-0009). Off by default.</summary>
    public bool DiagnosticsEnabled { get; init; }

    /// <summary>
    /// Hide the island while Windows duplicates the screen, for example to an HDMI projector (ADR-0029). On by
    /// default. In Duplicate mode the island then disappears from the user's own screen too.
    /// </summary>
    public bool HideWhenDuplicated { get; init; } = true;

    /// <summary>
    /// Leave the island and Lunar's other windows out of screenshots, recordings and screen sharing (ADR-0019, ADR-0051). On by default. The dock and the
    /// tray are always there.
    /// </summary>
    public bool HideInScreenshots { get; init; } = true;
}

public sealed record UsageSettings
{
    /// <summary>
    /// The user turned the Usage page on (ADR-0014). Off by default: until it is on, Lunar makes no network request and reads no token.
    /// Turning it on is the user's consent that Lunar contacts Anthropic with their own token.
    /// </summary>
    public bool Enabled { get; init; }
}

public sealed record RecorderSettings
{
    /// <summary>Absolute local folder for recordings, or null for the default. Never logged.</summary>
    public string? OutputDirectory { get; init; }

    /// <summary>Opaque id of the chosen microphone, or null for Automatic (the Windows default). Never logged.</summary>
    public string? InputDeviceId { get; init; }
}

public sealed record FocusSettings
{
    /// <summary>The minutes of the last focus session (ADR-0023).</summary>
    public int LastMinutes { get; init; } = FocusTimerRules.DefaultMinutes;
}

/// <summary>Windows' notifications in the island (ADR-0045).</summary>
public sealed record NotificationSettings
{
    /// <summary>A new notification opens the closed island for a few seconds. On by default; off means that none is read.</summary>
    public bool Enabled { get; init; } = true;

    /// <summary>Windows' own banners are held back with Do Not Disturb while Lunar runs. Only with <see cref="Enabled"/>. On by default.</summary>
    public bool HideBanners { get; init; } = true;

    /// <summary>Show the title and the text; off shows only which app it is. On by default.</summary>
    public bool ShowContent { get; init; } = true;

    /// <summary>The user was told once that Windows' banners are paused while Lunar runs.</summary>
    public bool Explained { get; init; }
}

/// <summary>The floating dock (ADR-0049).</summary>
public sealed record DockSettings
{
    /// <summary>Show the dock and let the Windows taskbar step aside. Off by default.</summary>
    public bool Enabled { get; init; }

    /// <summary>
    /// The pinned apps as one text (see <c>DockPins</c>); null until the dock was first shown, which then takes over the apps on the Windows taskbar.
    /// Only what the user pinned is kept, never which apps are open. Never logged.
    /// </summary>
    public string? Pins { get; init; }

    /// <summary>Icons grow under the pointer. On by default.</summary>
    public bool Magnify { get; init; } = true;

    /// <summary>How clear the glass is, in percent: 0 is solid, 100 is clear.</summary>
    public int Transparency { get; init; } = SettingsRules.DefaultTransparency;
}

/// <summary>The floating tray (ADR-0049): the clock, Wi-Fi, battery, the use of this PC and running downloads. Independent of the dock.</summary>
public sealed record TraySettings
{
    /// <summary>Off by default.</summary>
    public bool Enabled { get; init; }

    /// <summary>Where the panel with the clock, Wi-Fi, the battery and the other icons stands.</summary>
    public TrayCorner Corner { get; init; } = TrayCorner.LowerRight;

    /// <summary>Where the panel with RAM, CPU and GPU stands (ADR-0050).</summary>
    public TrayCorner UsageCorner { get; init; } = TrayCorner.LowerRight;

    /// <summary>How clear the glass is, in percent: 0 is solid, 100 is clear.</summary>
    public int Transparency { get; init; } = SettingsRules.DefaultTransparency;

    /// <summary>The rings for RAM, CPU and GPU. On by default.</summary>
    public bool Usage { get; init; } = true;

    /// <summary>
    /// A bar for the running downloads of the browsers. Off by default: it reads the browsers' own notes about downloads, which also hold names and
    /// addresses. Lunar uses only the sizes and keeps nothing.
    /// </summary>
    public bool BrowserDownloads { get; init; }

    /// <summary>A bar for the running download of Steam, read from Steam's own log. Off by default.</summary>
    public bool SteamDownloads { get; init; }
}

/// <summary>Short notices in the closed island (ADR-0038).</summary>
public sealed record NoticeSettings
{
    /// <summary>Charger, low battery, Bluetooth device and finished conversion. On by default.</summary>
    public bool Enabled { get; init; } = true;

    /// <summary>Volume and brightness too. Off by default: Windows shows its own bar for them.</summary>
    public bool Levels { get; init; }
}

public sealed record UpdateSettings
{
    /// <summary>Lunar asks GitHub once a day whether a newer version was released (ADR-0025). On by default; off means no request at all.</summary>
    public bool Check { get; init; } = true;
}

/// <summary>Screen translation (ADR-0028). The key is not here: it is kept encrypted on its own (<c>ITranslationKeyStore</c>).</summary>
public sealed record TranslateSettings
{
    public const string DefaultShortcut = "Ctrl+Alt+T";
    public const string AzureProvider = "Azure";

    /// <summary>Off: no shortcut, no button, no request.</summary>
    public bool Enabled { get; init; } = true;

    /// <summary>The language to translate into; null follows Lunar's language (English UI → Indonesian, Indonesian UI → English).</summary>
    public Lunar.Application.Abstractions.Translate.TranslationLanguage? Target { get; init; }

    /// <summary>The global shortcut, such as "Ctrl+Alt+T".</summary>
    public string Shortcut { get; init; } = DefaultShortcut;

    /// <summary>The service; only Azure AI Translator in this version.</summary>
    public string Provider { get; init; } = AzureProvider;

    /// <summary>The Azure resource's region, or null for a global resource. Not private: it names a data centre region.</summary>
    public string? Region { get; init; }

    /// <summary>The user allowed sending recognised text to the service (the one-time consent screen).</summary>
    public bool Consented { get; init; }
}

/// <summary>
/// User preferences (ADR-0011). Immutable; every default is a safe value, so a missing file or field is never an
/// error. Values are checked and repaired by <see cref="SettingsRules.Normalize"/>.
/// </summary>
public sealed record LunarSettings
{
    public static LunarSettings Defaults { get; } = new();

    public bool LaunchAtStartup { get; init; }

    /// <summary>BCP-47 language tag, or null to follow Windows.</summary>
    public string? Locale { get; init; }

    public IslandSettings Island { get; init; } = new();

    public AppearanceSettings Appearance { get; init; } = new();

    public MediaSettings Media { get; init; } = new();

    public ConversionSettings Conversion { get; init; } = new();

    public PrivacySettings Privacy { get; init; } = new();

    public UsageSettings Usage { get; init; } = new();

    public RecorderSettings Recorder { get; init; } = new();

    public FocusSettings Focus { get; init; } = new();

    public UpdateSettings Updates { get; init; } = new();

    public NoticeSettings Notices { get; init; } = new();

    public NotificationSettings Notifications { get; init; } = new();

    public TranslateSettings Translate { get; init; } = new();

    public DockSettings Dock { get; init; } = new();

    public TraySettings Tray { get; init; } = new();
}
