using Lunar.Application.Settings.Models;
using Lunar.Application.Shell.Models;
using Lunar.Desktop.Features.Dock;

namespace Lunar.Desktop.Features.Tray;

/// <summary>Sizes of the floating tray and where it stands (ADR-0049). Units of the window unless it says pixels. Pure.</summary>
internal static class TrayLayout
{
    /// <summary>The window has room for the widest and highest tray, so it stays where it is while the glass in it gets wider or higher.</summary>
    public const double WindowWidth = 560;
    public const double WindowHeight = 220;

    /// <summary>As high as the dock, which it stands beside.</summary>
    public const double RowHeight = DockLayout.PaneHeight;

    /// <summary>Between the glass and the right edge of the display.</summary>
    public const double Beside = 12;

    /// <summary>Between the glass and the upper or lower edge.</summary>
    public const double Edge = DockLayout.Below;

    /// <summary>How high the Windows taskbar is when it slides in; the tray stays above it.</summary>
    private const double Taskbar = 48;

    /// <summary>The window in its corner, in pixels.</summary>
    /// <param name="taskbarAway">The dock stands in place of the taskbar: the tray stands beside it.</param>
    /// <param name="taskbarSlides">The user lets the taskbar hide itself: it comes and goes.</param>
    public static PixelRect Place(DisplayInfo display, TrayCorner corner, bool taskbarAway, bool taskbarSlides)
    {
        ArgumentNullException.ThrowIfNull(display);
        var width = Pixels(WindowWidth, display.ScaleX);
        var height = Pixels(WindowHeight, display.ScaleY);
        var left = display.WorkArea.Right - width;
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
