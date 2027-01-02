using Lunar.Application.Shell.Models;
using Lunar.Domain.Shared;

namespace Lunar.Application.Abstractions.Shell;

/// <summary>
/// The Windows taskbar, which steps aside while Lunar's dock is on (ADR-0049). Nothing of Windows is changed but the taskbar's own "hide automatically"
/// choice and whether its window is shown. Expected failures are <see cref="Result"/> failures; no native type crosses this port.
/// </summary>
public interface ITaskbarControl : IDisposable
{
    /// <summary>Whether the taskbar is set to hide itself. Fast; callable from any thread. Fails with <see cref="ErrorCode.DeviceUnavailable"/> when there is no taskbar.</summary>
    Result<bool> HidesItself();

    /// <summary>
    /// Lets the taskbar slide away and keeps it away on one display. On every other display it only hides itself, which Windows knows for all of them at
    /// once: there it still comes when the pointer touches its edge, so no display is left without its apps. Call again when the display is another one or
    /// has another size. Takes about a second. Success only when it is really gone; after a failure the caller puts it back.
    /// </summary>
    /// <param name="display">The bounds of the display where something else takes its place, in pixels.</param>
    Task<Result> StepAsideAsync(PixelRect display, CancellationToken ct);

    /// <summary>
    /// Shows the taskbar again, set to hide itself or not, and waits until it stays: a third of a second, two at most. Callable from any thread, but not
    /// for the UI thread. Harmless when it is there already.
    /// </summary>
    Result PutBack(bool hidesItself);

    /// <summary>Begins to listen for <see cref="Renewed"/>. Harmless when already listening.</summary>
    Result Watch();

    void StopWatching();

    /// <summary>
    /// Windows made a new taskbar (Explorer started again), showed it again or the displays changed, so the taskbar may be back. Raised on a thread-pool thread; a
    /// throwing handler is isolated.
    /// </summary>
    event Action? Renewed;
}

/// <summary>Another process that puts the taskbar back when Lunar is ended by force (ADR-0049). It does nothing else and ends with Lunar.</summary>
public interface ITaskbarGuard : IDisposable
{
    /// <summary>Starts it. Harmless while it runs.</summary>
    Result Start();

    /// <summary>Ends it. Harmless when it does not run.</summary>
    void Stop();
}
