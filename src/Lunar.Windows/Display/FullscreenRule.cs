using Lunar.Application.Shell.Models;

namespace Lunar.Windows.Display;

/// <summary>What is known about a window: where it is and how it looks, never what it is called.</summary>
/// <param name="HasFrame">It has a caption, or a frame to size it by: an app that draws its own title bar may have only that.</param>
/// <param name="IsAside">A tool window or an overlay: it never takes the keyboard, or lets the pointer through.</param>
internal readonly record struct FrontWindow(PixelRect Bounds, bool HasFrame, bool IsMaximized, bool IsShown, bool IsWindowsShell, bool IsLunar, bool IsAside = false);

/// <summary>The pure rule behind <see cref="WindowsFullscreenMonitor"/> (ADR-0031 §3), testable without real apps.</summary>
internal static class FullscreenRule
{
    private const int Close = 2;

    /// <summary>True when <paramref name="window"/> is an app that fills the whole display, not only its work area.</summary>
    internal static bool Fills(FrontWindow window, PixelRect display, PixelRect workArea)
    {
        if (!window.IsShown || window.IsLunar || window.IsWindowsShell || display.Width <= 0 || display.Height <= 0 || !window.Bounds.Contains(display))
            return false;

        // Without a taskbar that takes room (it hides itself, or the display has none), an ordinary maximized window covers
        // the display too. It keeps its frame; a window that goes full screen gives it up.
        return !(window.IsMaximized && window.HasFrame && workArea == display);
    }

    /// <summary>True when <paramref name="window"/> is maximized or snapped on this display, so that it ends where the work area ends.</summary>
    /// <param name="window">Its bounds are what can be seen of it, without the invisible frame.</param>
    internal static bool TakesLowerEdge(FrontWindow window, PixelRect display, PixelRect workArea)
    {
        if (!window.IsShown || window.IsLunar || window.IsWindowsShell || window.IsAside || !window.HasFrame)
            return false;
        var (x, y) = (window.Bounds.X + (window.Bounds.Width / 2), window.Bounds.Y + (window.Bounds.Height / 2));
        if (x < display.X || x >= display.Right || y < display.Y || y >= display.Bottom)
            return false;
        return window.IsMaximized || Math.Abs(window.Bounds.Bottom - workArea.Bottom) <= Close;
    }

    /// <summary>
    /// The desktop, the taskbars, Task View and the full-height windows of Start, Search and the lock screen. Store apps are
    /// not affected: in front they are an ApplicationFrameWindow, not a CoreWindow.
    /// </summary>
    internal static bool IsShellClass(string className) => className is
        "Progman" or "WorkerW" or "Shell_TrayWnd" or "Shell_SecondaryTrayWnd" or "Windows.UI.Core.CoreWindow"
        or "XamlExplorerHostIslandWindow" or "MultitaskingViewFrame" or "ForegroundStaging";
}
