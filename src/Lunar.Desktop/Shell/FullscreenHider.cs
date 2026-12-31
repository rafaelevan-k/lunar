using Lunar.Application.Abstractions.Diagnostics;
using Lunar.Application.Abstractions.Shell;
using Lunar.Application.Settings;

namespace Lunar.Desktop.Shell;

/// <summary>
/// Reports <see cref="HideReason.Fullscreen"/> while an app fills the display the island is on and <c>island.hideInFullscreen</c> is on
/// (ADR-0031, FE-44).
/// <list type="bullet">
/// <item>Asked once at <see cref="Start"/>, then when the window in front, the displays or the setting change.</item>
/// <item>An answer that cannot be read never hides the island.</item>
/// <item>While the user has the island open over a full-screen app, Lunar itself is in front, so nothing is asked until it has closed.</item>
/// </list>
/// UI thread only, except the two change events, which are marshalled through <c>post</c>.
/// </summary>
internal sealed class FullscreenHider : IDisposable
{
    /// <summary>After the island moved to another display or was closed: long enough for the window in front and the position to settle.</summary>
    internal static readonly TimeSpan SettleTime = TimeSpan.FromMilliseconds(400);

    private readonly IFullscreenMonitor _monitor;
    private readonly IWindowEnvironment _environment;
    private readonly SettingsService _settings;
    private readonly Func<string?> _displayId;
    private readonly IslandVisibility _visibility;
    private readonly IOneShotTimer _timer;
    private readonly Action<Action> _post;
    private readonly IDiagnosticLog? _log;
    private bool _started;
    private bool _disposed;

    /// <param name="displayId">The display the island is on now; null when it is unknown, and then nothing hides.</param>
    public FullscreenHider(IFullscreenMonitor monitor, IWindowEnvironment environment, SettingsService settings, Func<string?> displayId,
        IslandVisibility visibility, IOneShotTimer timer, Action<Action> post, IDiagnosticLog? log = null)
    {
        ArgumentNullException.ThrowIfNull(monitor);
        ArgumentNullException.ThrowIfNull(environment);
        ArgumentNullException.ThrowIfNull(settings);
        ArgumentNullException.ThrowIfNull(displayId);
        ArgumentNullException.ThrowIfNull(visibility);
        ArgumentNullException.ThrowIfNull(timer);
        ArgumentNullException.ThrowIfNull(post);
        _monitor = monitor;
        _environment = environment;
        _settings = settings;
        _displayId = displayId;
        _visibility = visibility;
        _timer = timer;
        _post = post;
        _log = log;
    }

    private bool IsOn => _settings.Current.Island.HideInFullscreen;

    /// <summary>Decides once, before the island is first shown, and starts following changes. Call once.</summary>
    public void Start()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (_started)
            return;
        _started = true;
        _monitor.Changed += OnChanged;
        _environment.DisplaysChanged += OnDisplaysChanged;
        _settings.Changed += OnSettingsChanged;
        _visibility.UserClosed += EvaluateSoon;
        Listen();
        Evaluate();
    }

    public void Dispose()
    {
        if (_disposed)
            return;
        _disposed = true;
        _monitor.Changed -= OnChanged;
        _environment.DisplaysChanged -= OnDisplaysChanged;
        _settings.Changed -= OnSettingsChanged;
        _visibility.UserClosed -= EvaluateSoon;
        _timer.Dispose();
    }

    /// <summary>Asks again. Safe to call repeatedly.</summary>
    internal void Evaluate()
    {
        if (_disposed || !_started || (IsOn && _visibility.IsOpenedByUser))
            return;

        var hide = IsOn && _displayId() is { } id && _monitor.IsFullscreen(id) is { IsSuccess: true, Value: true }; // the adapter logs a failure
        if (hide == _visibility.Has(HideReason.Fullscreen))
            return;
        _log?.Write(new DiagnosticEvent(DiagnosticLevel.Information, hide ? "display.fullscreen.on" : "display.fullscreen.off", "FullscreenHider", "Evaluate"));
        _visibility.Set(HideReason.Fullscreen, hide);
    }

    // With the setting off nothing is followed at all; once started, the listener stays until Lunar exits.
    private void Listen()
    {
        if (IsOn)
            _monitor.Start(); // harmless when it already runs; a failure is logged by the adapter
    }

    private void EvaluateSoon()
    {
        if (!_disposed)
            _timer.Schedule(SettleTime, Evaluate);
    }

    // The two events below arrive on thread-pool threads.
    private void OnChanged()
    {
        if (!_disposed)
            _post(Evaluate);
    }

    private void OnDisplaysChanged()
    {
        if (!_disposed)
            _post(EvaluateSoon);
    }

    private void OnSettingsChanged(object? sender, SettingsChangedEventArgs e)
    {
        if (_disposed)
            return;
        if (e.Previous.Island.HideInFullscreen != e.Current.Island.HideInFullscreen)
        {
            _post(() =>
            {
                Listen();
                Evaluate();
            });
        }
        else if (e.Previous.Island.PreferredMonitorId != e.Current.Island.PreferredMonitorId)
        {
            _post(EvaluateSoon); // the island moves to the other display first
        }
    }
}
