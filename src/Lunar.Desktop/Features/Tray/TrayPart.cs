using System.Windows;
using Lunar.Application.Abstractions.Diagnostics;
using Lunar.Application.Abstractions.Shell;
using Lunar.Application.Settings;
using Lunar.Application.Settings.Models;
using Lunar.Application.Shell;
using Lunar.Application.Shell.Models;
using Lunar.Desktop.Glass;
using Lunar.Desktop.Shell;

namespace Lunar.Desktop.Features.Tray;

/// <summary>
/// The floating tray from its switch to its last trace (ADR-0049, FE-80). It works with and without the dock. While it is off, or an app fills the display,
/// nothing of it runs. UI thread only, except where it says so.
/// </summary>
internal sealed class TrayPart : IDisposable
{
    private readonly SettingsService _settings;
    private readonly IWindowEnvironment _environment;
    private readonly IFullscreenMonitor _fullscreen;
    private readonly IScreenBackdrop _backdrop;
    private readonly GlassPolicy _glass;
    private readonly Func<TrayViewModel> _model;
    private readonly Func<(bool Away, bool Slides)> _taskbar;
    private readonly CaptureExclusionGuard? _capture;
    private readonly Action<Action> _post;
    private readonly IDiagnosticLog? _log;
    private TrayWindow? _window;
    private TrayViewModel? _viewModel;
    private bool _covered;
    private bool _started;
    private bool _disposed;
    private double _told;

    /// <param name="taskbar">Whether the Windows taskbar is away for the dock, and whether it hides itself.</param>
    public TrayPart(SettingsService settings, IWindowEnvironment environment, IFullscreenMonitor fullscreen, IScreenBackdrop backdrop, GlassPolicy glass,
        Func<TrayViewModel> model, Func<(bool Away, bool Slides)> taskbar, CaptureExclusionGuard? capture, Action<Action> post, IDiagnosticLog? log = null)
    {
        ArgumentNullException.ThrowIfNull(settings);
        ArgumentNullException.ThrowIfNull(environment);
        ArgumentNullException.ThrowIfNull(fullscreen);
        ArgumentNullException.ThrowIfNull(backdrop);
        ArgumentNullException.ThrowIfNull(glass);
        ArgumentNullException.ThrowIfNull(model);
        ArgumentNullException.ThrowIfNull(taskbar);
        ArgumentNullException.ThrowIfNull(post);
        _settings = settings;
        _environment = environment;
        _fullscreen = fullscreen;
        _backdrop = backdrop;
        _glass = glass;
        _model = model;
        _taskbar = taskbar;
        _capture = capture;
        _post = post;
        _log = log;
    }

    /// <summary>The window, or null while the tray is off.</summary>
    internal TrayWindow? Window => _window;

    /// <summary>The part of the screen that the open island takes, in pixels; null while it is closed. Call <see cref="Arrange"/> when it changes.</summary>
    internal Func<PixelRect?>? OpenIsland { get; init; }

    /// <summary>What the tray takes at the right of the strip of the dock, in units of the window; 0 while it is off or in the other corner.</summary>
    internal double BesideDock => _window is not null && Corner == TrayCorner.LowerRight ? _window.Glass.ActualWidth + TrayLayout.Beside : 0;

    /// <summary><see cref="BesideDock"/> changed.</summary>
    internal event Action? WidthChanged;

    /// <summary>The tray was switched off and nothing of it is left.</summary>
    internal event Action? Gone;

    private TrayCorner Corner => _settings.Current.Tray.Corner;

    /// <summary>Call once.</summary>
    public void Start()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (_started)
            return;
        _started = true;
        _settings.Changed += OnSettingsChanged;
        Switch();
    }

    public void Dispose()
    {
        if (_disposed)
            return;
        _disposed = true;
        _settings.Changed -= OnSettingsChanged;
        TurnOff();
    }

    private void Switch()
    {
        var on = _settings.Current.Tray.Enabled;
        if (_disposed || on == _window is not null)
            return;
        if (on)
        {
            TurnOn();
        }
        else
        {
            TurnOff();
            Gone?.Invoke();
        }

        Log(on ? "tray.on" : "tray.off");
    }

    private void TurnOn()
    {
        _viewModel = _model();
        _window = new TrayWindow { DataContext = _viewModel };
        _capture?.Attach(_window); // left out of screen copies before it is first shown, or the glass would show itself
        _window.Attach(new GlassBackdrop(_backdrop, _window));
        _window.Glass.SizeChanged += OnPaneSizeChanged;
        _glass.Changed += ApplyLook;
        _environment.DisplaysChanged += OnDisplaysChanged;
        _environment.Start(); // harmless when it already runs, as below
        _fullscreen.Changed += OnFullscreenChanged;
        _fullscreen.Start(); // harmless when it already runs; a failure is logged by the adapter
        ApplyLook();
        _covered = IsCovered();
        Arrange();
    }

    private void TurnOff()
    {
        if (_window is not { } window)
            return;
        _window = null;
        _glass.Changed -= ApplyLook;
        _environment.DisplaysChanged -= OnDisplaysChanged;
        _fullscreen.Changed -= OnFullscreenChanged;
        window.Glass.SizeChanged -= OnPaneSizeChanged;
        window.Close();
        _viewModel?.Dispose();
        _viewModel = null;
        TellWidth();
    }

    /// <summary>Puts the tray where it belongs now, or takes it away while something else has the place. The taskbar, the dock or the island changed.</summary>
    internal void Arrange()
    {
        if (_window is not { } window)
            return;
        var display = Display();
        var (away, slides) = _taskbar();
        var place = TrayLayout.Place(display, Corner, away, slides);
        window.SetCorner(Corner);
        window.MoveTo(place, TrayLayout.WindowWidth);
        var width = window.Glass.ActualWidth;
        var height = window.Glass.ActualHeight;
        var taken = width > 0 && OpenIsland?.Invoke() is { } island && TrayLayout.Meet(TrayLayout.Glass(display, place, Corner, width, height), island);
        var shown = !_covered && !taken;
        if (shown)
        {
            _viewModel?.Resume();
            window.Show();
        }
        else
        {
            window.Hide();
            _viewModel?.Pause();
        }
    }

    private void ApplyLook()
    {
        var settings = _settings.Current;
        _window?.SetLook(settings.Tray.Transparency, _glass.IsSolid);
        _viewModel?.SetStill(MotionPolicy.InterfaceMotionOff(settings.Appearance, SystemParameters.ClientAreaAnimation));
    }

    private void OnPaneSizeChanged(object sender, SizeChangedEventArgs e)
    {
        TellWidth();
        if (e.HeightChanged)
            _post(Arrange); // a download bar came or went: the open island may be in the way now
    }

    private void TellWidth()
    {
        if (_told == BesideDock)
            return;
        _told = BesideDock;
        WidthChanged?.Invoke();
    }

    private DisplayInfo Display()
    {
        var displays = _environment.GetDisplays();
        if (displays.IsSuccess && IslandPlacement.SelectDisplay(displays.Value, _settings.Current.Island.PreferredMonitorId) is { IsSuccess: true } selected)
            return selected.Value;
        return DisplayInfo.Fallback;
    }

    private bool IsCovered() => _fullscreen.IsFullscreen(Display().Id) is { IsSuccess: true, Value: true };

    private void OnFullscreenChanged() => _post(() =>
    {
        if (_window is null || IsCovered() is var covered && covered == _covered)
            return;
        _covered = covered;
        Arrange();
    });

    private void OnDisplaysChanged() => _post(Arrange);

    private void OnSettingsChanged(object? sender, SettingsChangedEventArgs e)
    {
        if (e.Previous.Tray == e.Current.Tray && e.Previous.Appearance == e.Current.Appearance && e.Previous.Island.PreferredMonitorId == e.Current.Island.PreferredMonitorId)
            return;
        _post(() =>
        {
            Switch();
            ApplyLook();
            if (e.Previous.Tray.Corner == e.Current.Tray.Corner && e.Previous.Island.PreferredMonitorId == e.Current.Island.PreferredMonitorId)
                return;
            Arrange();
            TellWidth();
        });
    }

    private void Log(string id) => _log?.Write(new DiagnosticEvent(DiagnosticLevel.Information, id, nameof(TrayPart), "Switch"));
}
