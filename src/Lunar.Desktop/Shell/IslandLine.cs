using System.Windows.Media;

namespace Lunar.Desktop.Shell;

/// <summary>
/// The colour of the thin line around the Pill (ADR-0033 §4): a very faint white at rest and the activity's colour at low strength while something runs.
/// Decoration only; what runs is always shown by the content too. The colours are mixed with the island's black and stay opaque, so the wallpaper never
/// shows through the line. Pure.
/// </summary>
internal static class IslandLine
{
    /// <summary>How much white the resting line has.</summary>
    internal const double RestStrength = 0.16;

    /// <summary>How much of the activity's colour the line has.</summary>
    internal const double ActivityStrength = 0.5;

    /// <summary>The line for an activity. <paramref name="media"/> is the picture's main colour, or null when it has none.</summary>
    public static Color For(IslandActivity activity, Color? recording, Color? accent, Color? media) =>
        Tint(activity, recording, accent, media) is { } color ? OnBlack(color, ActivityStrength) : OnBlack(Colors.White, RestStrength);

    /// <summary>The line on glass (FE-78): the glass has its own rim, so there is none at rest, and the activity's colour lets the glass through.</summary>
    public static Color OnGlass(IslandActivity activity, Color? recording, Color? accent, Color? media) =>
        Tint(activity, recording, accent, media) is { } color ? Color.FromArgb(GlassAlpha, color.R, color.G, color.B) : Colors.Transparent;

    private const byte GlassAlpha = 0xA0;

    private static Color? Tint(IslandActivity activity, Color? recording, Color? accent, Color? media) => activity switch
    {
        IslandActivity.Recording => recording,
        IslandActivity.FocusCountdown => accent,
        IslandActivity.MediaPlaying => media,
        _ => null
    };

    private static Color OnBlack(Color color, double strength) => Color.FromRgb(
        (byte)Math.Round(color.R * strength), (byte)Math.Round(color.G * strength), (byte)Math.Round(color.B * strength));
}
