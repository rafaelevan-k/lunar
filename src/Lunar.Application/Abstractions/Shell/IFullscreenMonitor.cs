using Lunar.Domain.Shared;

namespace Lunar.Application.Abstractions.Shell;

/// <summary>
/// Whether the app in front fills a display (ADR-0031), so the island can stay out of films, games and slide shows.
/// Only the size, style and display of the window in front are read; titles and app names are never read or logged.
/// Expected failures are <see cref="Result"/> failures; no native type crosses this port.
/// </summary>
public interface IFullscreenMonitor : IDisposable
{
    /// <summary>
    /// Begins change notification. Harmless when already started. Waits at most a short, bounded time. Fails with
    /// <see cref="ErrorCode.IoFailure"/> when Windows does not allow it, and with <see cref="ErrorCode.InvalidInput"/>
    /// after disposal. <see cref="IsFullscreen"/> works without it.
    /// </summary>
    Result Start();

    /// <summary>
    /// Synchronous and fast; callable from any thread. True when the window in front covers the whole display with this
    /// <c>DisplayInfo.Id</c> and is not the desktop, the taskbar, Start, an ordinary maximized window or a window of
    /// Lunar. Fails with <see cref="ErrorCode.DeviceUnavailable"/> when the display or the window cannot be read; the
    /// caller then must not assume full screen.
    /// </summary>
    Result<bool> IsFullscreen(string displayId);

    /// <summary>
    /// The answer may have changed; ask again. Carries no data, is raised on a thread-pool thread, and a burst is
    /// coalesced into one event after a short quiet period. Handlers must marshal to the Dispatcher and must not throw;
    /// a throwing handler is isolated.
    /// </summary>
    event Action? Changed;
}
