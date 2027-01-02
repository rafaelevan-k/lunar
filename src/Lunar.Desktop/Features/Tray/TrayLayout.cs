using Lunar.Application.Settings.Models;
using Lunar.Application.Shell.Models;
using Lunar.Desktop.Features.Dock;

namespace Lunar.Desktop.Features.Tray;

/// <summary>Sizes of the floating tray and where it stands (ADR-0049). Units of the window unless it says pixels. Pure.</summary>
internal static class TrayLayout
{
    /// <summary>The window has room for the widest panel, so it stays where it is while the glass in it gets wider.</summary>
    public const double WindowWidth = 560;
    public const double UsageWindowWidth = 340;
    public const double WindowHeight = 220;

    /// <summary>At the lower edge a panel is as high as the dock, which it stands beside.</summary>
    public const double RowHeight = DockLayout.PaneHeight;

    /// <summary>At the upper edge it is as high as the closed island (ADR-0050).</summary>
    public const double SlimHeight = Shell.IslandLayout.IdleHeight;

    /// <summary>Between the two panels in the same corner.</summary>
    public const double Gap = 8;

    /// <summary>Between the glass and the right edge of the display.</summary>
    public const double Beside = 12;

    /// <summary>Between the glass and the upper or lower edge.</summary>
    public const double Edge = DockLayout.Below;

    /// <summary>How high the Windows taskbar is when it slides in; the tray stays above it.</summary>
    private const double Taskbar = 48;

    /// <summary>A panel that opens from an icon is as wide as this without the margins of its glass, and the window has room for the highest.</summary>
    public const double FlyoutWidth = 300;
    public const double FlyoutWindowWidth = FlyoutWidth + (2 * SideEdge);
    public const double FlyoutWindowHeight = 560;
    private const double SideEdge = 12;

    /// <summary>The window of such a panel, in pixels: in the middle of its icon as far as the display allows, next to the tray.</summary>
    /// <param name="panel">The glass of the tray, in pixels.</param>
    public static PixelRect Flyout(DisplayInfo display, PixelRect panel, PixelRect icon, bool below)
    {
        ArgumentNullException.ThrowIfNull(display);
        ArgumentNullException.ThrowIfNull(panel);
        ArgumentNullException.ThrowIfNull(icon);
        var width = Pixels(FlyoutWindowWidth, display.ScaleX);
        var height = Pixels(FlyoutWindowHeight, display.ScaleY);
        var left = Math.Clamp(icon.X + ((icon.Width - width) / 2), display.Bounds.X, Math.Max(display.Bounds.X, display.Bounds.Right - width));
        return new PixelRect(left, below ? panel.Bottom : panel.Y - height, width, height);
    }

    public static double PaneHeight(TrayCorner corner) => corner == TrayCorner.UpperRight ? SlimHeight : RowHeight;

    /// <summary>What is kept free at the upper edge for a panel there, in pixels: windows begin a little below the glass.</summary>
    public static int UpperStrip(DisplayInfo display)
    {
        ArgumentNullException.ThrowIfNull(display);
        return (int)Math.Ceiling((Edge + SlimHeight + DockLayout.Above) * display.ScaleY);
    }

    /// <summary>The window in its corner, in pixels.</summary>
    /// <param name="windowWidth">In units of the window.</param>
    /// <param name="beside">What the other panel takes at the right of this one, in units of the window.</param>
    /// <param name="taskbarAway">The dock stands in place of the taskbar: the tray stands beside it.</param>
    /// <param name="taskbarSlides">The user lets the taskbar hide itself: it comes and goes.</param>
    public static PixelRect Place(DisplayInfo display, TrayCorner corner, double windowWidth, double beside, bool taskbarAway, bool taskbarSlides)
    {
        ArgumentNullException.ThrowIfNull(display);
        var width = Pixels(windowWidth, display.ScaleX);
        var height = Pixels(WindowHeight, display.ScaleY);
        var left = display.WorkArea.Right - width - Pixels(beside, display.ScaleX);
        if (corner == TrayCorner.UpperRight)
            return new PixelRect(left, display.WorkArea.Y, width, height);
        var bottom = taskbarAway ? display.Bounds.Bottom
            : taskbarSlides ? Math.Min(display.WorkArea.Bottom, display.Bounds.Bottom - Pixels(Taskbar, display.ScaleY))
            : display.WorkArea.Bottom;
        return new PixelRect(left, bottom - height, width, height);
    }

    /// <summary>The glass in that window, in pixels.</summary>
    public static PixelRect Glass(DisplayInfo display, PixelRect window, TrayCorner corner, double width, double height)
    {
        ArgumentNullException.ThrowIfNull(display);
        ArgumentNullException.ThrowIfNull(window);
        var wide = Pixels(width, display.ScaleX);
        var high = Pixels(height, display.ScaleY);
        var edge = Pixels(Edge, display.ScaleY);
        return new PixelRect(window.Right - Pixels(Beside, display.ScaleX) - wide, corner == TrayCorner.UpperRight ? window.Y + edge : window.Bottom - edge - high, wide, high);
    }

    public static bool Meet(PixelRect one, PixelRect other)
    {
        ArgumentNullException.ThrowIfNull(one);
        ArgumentNullException.ThrowIfNull(other);
        return one.X < other.Right && other.X < one.Right && one.Y < other.Bottom && other.Y < one.Bottom;
    }

    private static int Pixels(double units, double scale) => (int)Math.Round(units * scale, MidpointRounding.AwayFromZero);
}
