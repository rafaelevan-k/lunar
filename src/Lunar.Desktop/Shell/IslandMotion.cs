namespace Lunar.Desktop.Shell;

/// <summary>How a movement of the island feels (ADR-0035): how quick its spring is, and how much it swings.</summary>
/// <param name="Period">Seconds of one undamped swing of the height.</param>
/// <param name="Damping">0.78 goes about 2 % past the target once; 0.95 shows no swing.</param>
internal sealed record IslandMotion(double Period, double Damping)
{
    /// <summary>The width is slightly ahead of the height.</summary>
    internal const double WidthLead = 0.9;

    /// <summary>The page starts to appear at this part of the growth.</summary>
    internal const double ContentFrom = 0.4;

    /// <summary>What the closed pill shows (sound bars, buttons) starts to appear at this part of the growth, on the way down.</summary>
    internal const double PillFrom = 0.5;

    internal static readonly IslandMotion Open = new(0.38, 0.78);

    /// <summary>A little quicker, and without a swing: 2 % of the panel would be a sixth of the small pill.</summary>
    internal static readonly IslandMotion Close = new(0.32, 0.95);

    /// <summary>The closed pill gets wider or narrower for what it shows.</summary>
    internal static readonly IslandMotion Resize = new(0.30, 0.85);
}
