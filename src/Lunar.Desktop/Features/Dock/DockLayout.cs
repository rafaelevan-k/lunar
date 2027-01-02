using Lunar.Application.Shell.Models;

namespace Lunar.Desktop.Features.Dock;

/// <summary>Sizes of the dock and where it stands (ADR-0049). Units of the window unless it says pixels. Pure.</summary>
internal static class DockLayout
{
    public const double IconSize = 40;
    public const double IconGap = 8;

    /// <summary>Between the glass and the icons at the left and the right.</summary>
    public const double Padding = 9;

    /// <summary>Between the glass and the icons above and below them. Below is the mark of an open app.</summary>
    public const double Head = 6;
    public const double Foot = 12;
    public const double Radius = 20;

    /// <summary>Between the glass and the lower edge of the display.</summary>
    public const double Below = 8;

    /// <summary>Between the glass and the windows above it.</summary>
    public const double Above = 4;

    /// <summary>Transparent, above the glass and beside it, for what grows out of it.</summary>
    public const double Room = 40;

    public const double PaneHeight = Head + IconSize + Foot;

    /// <summary>The height of the window.</summary>
    public const double WindowHeight = Room + PaneHeight + Below;

    /// <summary>The widest the glass gets on this display.</summary>
    /// <param name="beside">What the tray takes at the right of the same strip. The dock leaves the middle when it has to (ADR-0050).</param>
    public static double MaxPaneWidth(DisplayInfo display, double beside = 0)
    {
        ArgumentNullException.ThrowIfNull(display);
        return Math.Max(IconSize + (2 * Padding), (display.Bounds.Width / display.ScaleX) - (2 * Room) - beside);
    }

    /// <summary>How many icons fit, Start included.</summary>
    public static int Capacity(DisplayInfo display, double beside = 0) => Math.Max(2, (int)((MaxPaneWidth(display, beside) - (2 * Padding) + IconGap) / (IconSize + IconGap)));

    /// <summary>How much of the display at its lower edge belongs to the dock, in pixels.</summary>
    public static int StripHeight(DisplayInfo display)
    {
        ArgumentNullException.ThrowIfNull(display);
        return (int)Math.Ceiling((Above + PaneHeight + Below) * display.ScaleY);
    }

    /// <summary>The window in the middle of the lower edge, or as far left of it as the tray needs, in pixels.</summary>
    /// <param name="beside">What the tray takes at the right of the same strip, in units of the window.</param>
    /// <param name="overTaskbar">The Windows taskbar did not step aside: the dock stands above it.</param>
    public static PixelRect Place(DisplayInfo display, double windowWidth, double beside, bool overTaskbar)
    {
        ArgumentNullException.ThrowIfNull(display);
        var width = (int)Math.Round(windowWidth * display.ScaleX, MidpointRounding.AwayFromZero);
        var height = (int)Math.Round(WindowHeight * display.ScaleY, MidpointRounding.AwayFromZero);
        var bottom = overTaskbar ? display.WorkArea.Bottom : display.Bounds.Bottom;
        var middle = display.Bounds.X + ((display.Bounds.Width - width) / 2);
        var left = Math.Max(display.Bounds.X, Math.Min(middle, display.Bounds.Right - (int)Math.Ceiling(beside * display.ScaleX) - width));
        return new PixelRect(left, bottom - height, width, height);
    }
}
