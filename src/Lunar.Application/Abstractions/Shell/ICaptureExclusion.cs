using Lunar.Domain.Shared;

namespace Lunar.Application.Abstractions.Shell;

/// <summary>
/// Keeps Lunar's own top-level windows out of screen sharing, screenshots and recordings while they stay
/// visible on the user's display (ADR-0019), unless the user wants them there (ADR-0051).
/// The handle is the window's HWND as a number; no native type crosses this port. Expected failures are
/// <see cref="Result"/> failures, never exceptions.
/// </summary>
public interface ICaptureExclusion
{
    /// <summary>
    /// Excludes the window from capture and confirms it by reading the applied setting back. Safe to call again
    /// for the same window. Fails with:
    /// <list type="bullet">
    /// <item><see cref="ErrorCode.InvalidInput"/> when the handle is zero or not a live window;</item>
    /// <item><see cref="ErrorCode.Unsupported"/> when this Windows build cannot exclude windows from capture, or
    /// the setting read back is not the one asked for;</item>
    /// <item><see cref="ErrorCode.AccessDenied"/> when Windows refuses, for example for a window of another
    /// process or a child window.</item>
    /// </list>
    /// </summary>
    Result Exclude(nint windowHandle);

    /// <summary>
    /// From now on, excludes every top-level window this process creates or shows, including the ones Lunar does
    /// not build itself: tooltips, menus, Windows' file and folder pickers and message boxes (FE-30). Lunar's own
    /// windows still call <see cref="Exclude"/> as soon as they have a handle, because this watcher learns of a
    /// window only through a queued notification. Call on the UI thread, which must keep pumping messages; dispose
    /// the result on the same thread to stop. Fails with <see cref="ErrorCode.Unsupported"/> on a build that cannot
    /// exclude windows, and with <see cref="ErrorCode.InvalidInput"/> when a watcher is already running.
    /// </summary>
    Result<IDisposable> ExcludeEveryNewWindow();

    /// <summary>
    /// This window is always in screenshots, recordings and screen sharing: the dock, the tray and what they open. Call it once the window has a handle; it
    /// counts until the window is closed. Fails like <see cref="Exclude"/>.
    /// </summary>
    Result Include(nint windowHandle);

    /// <summary>
    /// Whether all other windows of Lunar are left out, the open ones at once and every later one that <see cref="ExcludeEveryNewWindow"/> sees. True
    /// before the first call. Fails with <see cref="ErrorCode.AccessDenied"/> when Windows refused it for a window that can be seen.
    /// </summary>
    Result SetHiding(bool hides);
}
