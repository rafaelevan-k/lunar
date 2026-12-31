using Lunar.Application.Shell.Models;

namespace Lunar.Windows.Display;

/// <summary>What is known about the window in front: where it is and how it looks, never what it is called.</summary>
internal readonly record struct FrontWindow(PixelRect Bounds, bool HasCaption, bool IsMaximized, bool IsShown, bool IsWindowsShell, bool IsLunar);

/// <summary>The pure rule behind <see cref="WindowsFullscreenMonitor"/> (ADR-0031 §3), testable without real apps.</summary>
internal static class FullscreenRule
{
    /// <summary>True when <paramref name="window"/> is an app that fills the whole display, not only its work area.</summary>
    internal static bool Fills(FrontWindow window, PixelRect display, PixelRect workArea)
    {
        if (!window.IsShown || window.IsLunar || window.IsWindowsShell || display.Width <= 0 || display.Height <= 0 || !window.Bounds.Contains(display))
            return false;

        // Without a taskbar that takes room (it hides itself, or the display has none), an ordinary maximized window covers
        // the display too. It keeps its caption; a window that goes full screen gives it up.
        return !(window.IsMaximized && window.HasCaption && workArea == display);
    }

    /// <summary>
    /// The desktop, the taskbars, Task View and the full-height windows of Start, Search and the lock screen. Store apps are
    /// not affected: in front they are an ApplicationFrameWindow, not a CoreWindow.
    /// </summary>
    internal static bool IsShellClass(string className) => className is
        "Progman" or "WorkerW" or "Shell_TrayWnd" or "Shell_SecondaryTrayWnd" or "Windows.UI.Core.CoreWindow"
        or "XamlExplorerHostIslandWindow" or "MultitaskingViewFrame" or "ForegroundStaging";
}
