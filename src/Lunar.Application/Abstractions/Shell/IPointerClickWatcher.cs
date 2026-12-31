using Lunar.Application.Shell.Models;
using Lunar.Domain.Shared;

namespace Lunar.Application.Abstractions.Shell;

/// <summary>
/// Reports clicks and taps anywhere on the desktop while it runs (ADR-0030), so the open island can close when the
/// user clicks somewhere else. Run it only while the island is open. It never delays the mouse, never reads the
/// keyboard, and stores and logs nothing about a click. Expected failures are <see cref="Result"/> failures; no native
/// type crosses this port.
///
/// Windows does not report clicks made while a program running as administrator is in front, nor taps in an app that
/// handles touch itself. The island then simply stays open.
/// </summary>
public interface IPointerClickWatcher : IDisposable
{
    /// <summary>
    /// Begins reporting. Harmless when already running. Waits at most a short, bounded time. Fails with
    /// <see cref="ErrorCode.IoFailure"/> when Windows does not allow it, and with <see cref="ErrorCode.InvalidInput"/>
    /// after disposal; the caller then leaves the island open.
    /// </summary>
    Result Start();

    /// <summary>
    /// Ends reporting. Harmless when not running. A click that was already being reported may still arrive just after
    /// this returns.
    /// </summary>
    void Stop();

    /// <summary>
    /// A button was pressed and released. Raised on a background thread: handlers must marshal to the Dispatcher and
    /// must not throw; a throwing handler is isolated.
    /// </summary>
    event Action<PointerClick>? Clicked;
}
