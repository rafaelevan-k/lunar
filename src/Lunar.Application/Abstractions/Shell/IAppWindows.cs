using Lunar.Application.Dock;
using Lunar.Domain.Shared;

namespace Lunar.Application.Abstractions.Shell;

/// <summary>
/// The open windows that belong in a dock: those with a button on the Windows taskbar (ADR-0049). Titles stay in memory; nothing about windows or apps is
/// logged. Expected failures are <see cref="Result"/> failures; no native type crosses this port.
/// </summary>
public interface IAppWindows : IDisposable
{
    /// <summary>Follows windows that open, close, change their title or come to the front, by the events of Windows. Harmless when already started.</summary>
    Result Start();

    /// <summary>Nothing is followed from here on.</summary>
    void Stop();

    /// <summary>Call <see cref="Read"/> again. Raised on a thread-pool thread; a burst is one event. A throwing handler is isolated.</summary>
    event Action? Changed;

    /// <summary>The windows now, the one in front first. Takes some milliseconds: never call it on the UI thread.</summary>
    IReadOnlyList<AppWindow> Read();

    /// <summary>
    /// Shows the window in front of the others, also when it was minimized. Fails with <see cref="ErrorCode.AccessDenied"/> when Windows does not let
    /// Lunar do that, as with an app that runs as administrator, and with <see cref="ErrorCode.InvalidInput"/> when the window is gone.
    /// </summary>
    Result BringForward(long window);

    /// <summary>As <see cref="BringForward"/>.</summary>
    Result Minimize(long window);

    /// <summary>Asks the app to close the window, as its own cross does. The app may ask the user first. Never ends an app by force.</summary>
    Result Close(long window);
}

/// <summary>Installed apps: what they are called, what they look like, and opening one (ADR-0049).</summary>
public interface IAppCatalog
{
    /// <summary>Name and picture, or null when there is no such app any more. Slow the first time and kept after that; never call it on the UI thread.</summary>
    Task<AppFace?> DescribeAsync(string app, CancellationToken ct);

    /// <summary>
    /// Opens the app, or one more window of it. <see cref="ErrorCode.InvalidInput"/> for a name that is no app, <see cref="ErrorCode.IoFailure"/> when
    /// Windows cannot open it.
    /// </summary>
    Result Open(string app);

    /// <summary>The apps with a button on the Windows taskbar, in its order, without buttons that are no app; empty when they cannot be read. Call it while the taskbar is shown, off the UI thread.</summary>
    IReadOnlyList<string> OnTaskbar();
}

/// <summary>Parts of Windows that open from the taskbar, and open from the dock too (ADR-0049).</summary>
public interface IShellPanels
{
    /// <summary>Opens the Start menu, or closes it when it is open.</summary>
    Result OpenStart();

    /// <summary>
    /// Opens Windows' own panel with the tray icons of other apps, or closes it when it is open. Takes up to a second.
    /// <see cref="ErrorCode.Unsupported"/> when it did not happen.
    /// </summary>
    Task<Result> ToggleTrayIconsAsync(CancellationToken ct);
}
