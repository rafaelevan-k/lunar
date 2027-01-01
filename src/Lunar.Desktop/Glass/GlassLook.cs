namespace Lunar.Desktop.Glass;

/// <summary>What a transparency of 0 (solid) to 100 (clear) means for a pane of glass (ADR-0049). Pure.</summary>
internal static class GlassLook
{
    /// <summary>How solid the ground under text has to be, so that it keeps 4.5 : 1 whatever is behind, in the dark and the light palette.</summary>
    public const double TextNeeds = 0.66;

    /// <summary>How solid the tint of the glass is. Never quite nothing, or a white page behind would leave no pane to see.</summary>
    public static double Tint(int transparency) => 0.06 + (0.86 * (1 - Clear(transparency)));

    /// <summary>How solid the plate under text is: what the glass does not give.</summary>
    public static double Plate(int transparency) => Math.Max(0, (TextNeeds - Tint(transparency)) / (1 - Tint(transparency)));

    /// <summary>How soft the picture behind is: the clearer the glass, the sharper.</summary>
    public static int Blur(int transparency) => (int)Math.Round(3 + (9 * (1 - Clear(transparency))), MidpointRounding.AwayFromZero);

    private static double Clear(int transparency) => Math.Clamp(transparency, 0, 100) / 100d;
}
