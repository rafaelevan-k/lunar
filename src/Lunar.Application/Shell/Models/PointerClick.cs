namespace Lunar.Application.Shell.Models;

/// <summary>
/// One press and release of a mouse button (or a tap), in physical pixels (ADR-0030). It says where, never on what:
/// no window title, app name or time. It is compared with the island's outline and then forgotten; never log it.
/// </summary>
/// <param name="OnLunarWindow">The press or the release landed on a window of Lunar.</param>
/// <param name="DragThresholdX">How far Windows lets the pointer move sideways before it calls it a drag.</param>
/// <param name="DragThresholdY">The same, up and down.</param>
public readonly record struct PointerClick(
    PixelPoint Press, PixelPoint Release, bool OnLunarWindow, int DragThresholdX, int DragThresholdY)
{
    /// <summary>The pointer moved further than the Windows drag threshold between press and release.</summary>
    public bool IsDrag =>
        Math.Abs((long)Release.X - Press.X) > DragThresholdX || Math.Abs((long)Release.Y - Press.Y) > DragThresholdY;

    /// <summary>
    /// A click that should close the open island: press and release both outside its outline, not a drag (so a file can
    /// be dragged from Explorer to the Converter), and not on another Lunar window.
    /// </summary>
    public bool IsOutside(PixelRect island)
    {
        ArgumentNullException.ThrowIfNull(island);
        return !OnLunarWindow && !IsDrag && !island.Contains(Press) && !island.Contains(Release);
    }
}
