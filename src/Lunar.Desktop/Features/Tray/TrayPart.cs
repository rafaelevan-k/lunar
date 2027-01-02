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
/// The floating tray from its switch to its last trace (ADR-0049, ADR-0050): a panel with the clock and the icons, and one with the use of this PC. It works with and without the dock. While it is off, or an app fills the display,
/// nothing of it runs. UI thread only, except where it says so.
/// </summary>
internal sealed class TrayPart : IDisposable
{
    private readonly SettingsService _settings;
    private readonly IWindowEnvironment _environment;
    private readonly IFullscreenMonitor _fullscreen;
    private readonly IScreenBackdrop _backdrop;
    private readonly GlassPolicy _glass;
    private readonly IScreenStrip _strip;
    private readonly Action<OwnStrip?> _tellStrip;
    private readonly Func<IPointerClickWatcher> _clicks;
    private readonly Func<TrayViewModel> _model;
    private readonly Func<UsageViewModel> _usageModel;
    private readonly Func<(bool Away, bool Slides)> _taskbar;
    private readonly CaptureExclusionGuard? _capture;
    private readonly Action<Action> _post;
    private readonly IDiagnosticLog? _log;
    private TrayWindow? _window;
    private TrayViewModel? _viewModel;
    private TrayFlyouts? _flyouts;
    private UsageWindow? _usage;
    private UsageViewModel? _usageViewModel;
    private readonly SemaphoreSlim _stripSteps = new(1, 1);
    private (string Display, PixelRect Bounds, int Height)? _reserved;
    private bool _covered;
    private bool _started;
    private bool _disposed;
    private double _told;
    private bool _still;

    /// <param name="strip">Used by nobody else: what is kept free at the upper edge while a panel stands there.</param>
    /// <param name="tellStrip">Told of that strip, so that the other parts of Lunar do not make room for it.</param>
    /// <param name="clicks">Makes one for the panels that open from the icons.</param>
    /// <param name="taskbar">Whether the Windows taskbar is away for the dock, and whether it hides itself.</param>
    public TrayPart(SettingsService settings, IWindowEnvironment environment, IFullscreenMonitor fullscreen, IScreenBackdrop backdrop, GlassPolicy glass,
        IScreenStrip strip, Action<OwnStrip?> tellStrip, Func<IPointerClickWatcher> clicks, Func<TrayViewModel> model, Func<UsageViewModel> usage, Func<(bool Away, bool Slides)> taskbar, CaptureExclusionGuard? capture, Action<Action> post, IDiagnosticLog? log = null)
    {
        ArgumentNullException.ThrowIfNull(settings);
        ArgumentNullException.ThrowIfNull(environment);
        ArgumentNullException.ThrowIfNull(fullscreen);
        ArgumentNullException.ThrowIfNull(backdrop);
        ArgumentNullException.ThrowIfNull(glass);
        ArgumentNullException.ThrowIfNull(strip);
        ArgumentNullException.ThrowIfNull(tellStrip);
        ArgumentNullException.ThrowIfNull(clicks);
        ArgumentNullException.ThrowIfNull(model);
        ArgumentNullException.ThrowIfNull(usage);
        ArgumentNullException.ThrowIfNull(taskbar);
        ArgumentNullException.ThrowIfNull(post);
        _settings = settings;
        _environment = environment;
        _fullscreen = fullscreen;
        _backdrop = backdrop;
        _glass = glass;
        _strip = strip;
        _tellStrip = tellStrip;
        _clicks = clicks;
        _model = model;
        _usageModel = usage;
        _taskbar = taskbar;
        _capture = capture;
        _post = post;
        _log = log;
    }

    /// <summary>The panel with the clock and the icons, or null while the tray is off.</summary>
    internal TrayWindow? Window => _window;

    /// <summary>The panel with RAM, CPU and GPU, or null while it is not shown.</summary>
    internal UsageWindow? Usage => _usage;

    /// <summary>The panel that is open from an icon, or null.</summary>
    internal FlyoutWindow? Flyout => _flyouts?.Window;

    /// <summary>The strip has been asked for or given back; for tests.</summary>
    internal Task Settled { get; private set; } = Task.CompletedTask;

    /// <summary>The part of the screen that the open island takes, in pixels; null while it is closed. Call <see cref="Arrange"/> when it changes.</summary>
    internal Func<PixelRect?>? OpenIsland { get; init; }

    /// <summary>The dock has stepped away from the lower edge: what stands there goes with it (ADR-0051). Call <see cref="Arrange"/> when it changes.</summary>
    internal Func<bool>? IsLowerEdgeAway { get; init; }

    /// <summary>A panel that opened from an icon at the lower edge is in use.</summary>
    internal bool HoldsLowerEdge => Flyout is not null && Corner == TrayCorner.LowerRight;

    /// <summary>What the tray takes at the right of the strip of the dock, in units of the window; 0 while it is off or in the other corner.</summary>
    internal double BesideDock
    {
        get
        {
            var widths = new TrayPanelWindow?[] { Corner == TrayCorner.LowerRight ? _window : null, UsageCorner == TrayCorner.LowerRight ? _usage : null }
                .Where(panel => panel is not null).Select(panel => panel!.Glass.ActualWidth).Where(width => width > 0).ToList();
            return widths.Count == 0 ? 0 : TrayLayout.Beside + widths.Sum() + ((widths.Count - 1) * TrayLayout.Gap);
        }
    }

    /// <summary><see cref="BesideDock"/> changed.</summary>
    internal event Action? WidthChanged;

    /// <summary>The tray was switched off and nothing of it is left.</summary>
    internal event Action? Gone;

    private TrayCorner Corner => _settings.Current.Tray.Corner;

    private TrayCorner UsageCorner => _settings.Current.Tray.UsageCorner;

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
        _reserved = null;
        _strip.Release(); // Lunar is closing: not put off
        _tellStrip(null);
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
        Prepare(_window);
        _flyouts = new TrayFlyouts(_clicks(), _backdrop, _capture, _post);
        _viewModel.FlyoutWanted += ToggleFlyout;
        _viewModel.IconsPlace = () => _window is { IsVisible: true } shown
            ? new TrayIconsPlace(TrayFlyouts.On(shown.IconsButton), TrayFlyouts.On(shown.Glass), Corner == TrayCorner.UpperRight)
            : null;
        _viewModel.FlyoutUnwanted += _flyouts.Close;
        ShowOrDropUsage();
        _glass.Changed += ApplyLook;
        _environment.DisplaysChanged += OnDisplaysChanged;
        _environment.Start(); // harmless when it already runs, as below
        _fullscreen.Changed += OnFullscreenChanged;
        _fullscreen.Start(); // harmless when it already runs; a failure is logged by the adapter
        ApplyLook();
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
        _flyouts?.Dispose();
        _flyouts = null;
        DropUsage();
        FollowStrip(window); // the strip goes before the window it belongs to
        window.Glass.SizeChanged -= OnPaneSizeChanged;
        window.Close();
        _viewModel?.Dispose();
        _viewModel = null;
        TellWidth();
    }

    private void ToggleFlyout(TrayFlyout flyout)
    {
        if (_window is not { IsVisible: true } window || _viewModel is not { } model || _flyouts is not { } flyouts)
            return;
        flyouts.Toggle(flyout, model, () => TrayFlyouts.On(window.Glass), TrayFlyouts.On(window.IconOf(flyout)), Corner == TrayCorner.UpperRight, Display(),
            _settings.Current.Tray.Transparency, _glass.IsSolid);
    }

    private void Prepare(TrayPanelWindow window)
    {
        _capture?.KeepVisible(window); // in screenshots, whatever the user chose for the island (ADR-0051)
        window.Attach(new GlassBackdrop(_backdrop, window));
        window.Glass.SizeChanged += OnPaneSizeChanged;
    }

    private void ShowOrDropUsage()
    {
        if (!_settings.Current.Tray.Usage || _window is null)
        {
            DropUsage();
            return;
        }

        if (_usage is not null)
            return;
        _usageViewModel = _usageModel();
        _usage = new UsageWindow { DataContext = _usageViewModel };
        Prepare(_usage);
    }

    private void DropUsage()
    {
        if (_usage is not { } usage)
            return;
        _usage = null;
        usage.Glass.SizeChanged -= OnPaneSizeChanged;
        usage.Close();
        _usageViewModel?.Dispose();
        _usageViewModel = null;
    }

    /// <summary>Puts the tray where it belongs now, or takes it away while something else has the place. The taskbar, the dock or the island changed.</summary>
    internal void Arrange()
    {
        if (_window is not { } window)
            return;
        _covered = IsCovered(); // it may be another display now
        var display = Display();
        var taskbar = _taskbar();
        Arrange(window, Corner, beside: 0, display, taskbar, () => _viewModel?.Resume(), () => _viewModel?.Pause());
        if (_usage is { } usage)
        {
            var beside = UsageCorner == Corner && window.Glass.ActualWidth > 0 ? window.Glass.ActualWidth + TrayLayout.Gap : 0;
            Arrange(usage, UsageCorner, beside, display, taskbar, () => _usageViewModel?.Resume(), () => _usageViewModel?.Pause());
        }

        if (!window.IsUp)
            _flyouts?.Close();
        FollowStrip(window);
    }

    private void Arrange(TrayPanelWindow window, TrayCorner corner, double beside, DisplayInfo display, (bool Away, bool Slides) taskbar, Action resume, Action pause)
    {
        var place = TrayLayout.Place(display, corner, window.Width, beside, taskbar.Away, taskbar.Slides);
        window.SetCorner(corner);
        window.MoveTo(place, window.Width);
        var width = window.Glass.ActualWidth;
        var height = window.Glass.ActualHeight;
        var taken = width > 0 && OpenIsland?.Invoke() is { } island && TrayLayout.Meet(TrayLayout.Glass(display, place, corner, width, height), island);
        var gone = _covered || taken;
        if (!gone && !(corner == TrayCorner.LowerRight && IsLowerEdgeAway?.Invoke() == true))
        {
            resume();
            window.Appear(_still);
        }
        else
        {
            window.Vanish(still: gone || _still);
            pause();
        }
    }

    // Kept while an app fills the display too, as the taskbar does: otherwise every window would jump twice.
    private void FollowStrip(TrayWindow window)
    {
        (string, PixelRect, int)? wanted = null;
        var display = Display();
        if (_window is not null && (Corner == TrayCorner.UpperRight || (_usage is not null && UsageCorner == TrayCorner.UpperRight)))
            wanted = (display.Id, display.Bounds, TrayLayout.UpperStrip(display));
        if (wanted == _reserved)
            return;
        _reserved = wanted;
        // When Lunar exits, the windows are closed before this: a closed one has no handle to ask for, and giving the strip back needs none.
        var handle = wanted is null ? 0 : new System.Windows.Interop.WindowInteropHelper(window).EnsureHandle();
        Settled = MoveStripAsync(handle, display, wanted?.Item3);
    }

    // One after the other: each waits for Explorer.
    private async Task MoveStripAsync(nint handle, DisplayInfo display, int? height)
    {
        await _stripSteps.WaitAsync();
        try
        {
            if (_disposed)
                return;
            if (height is not { } high)
            {
                await Task.Run(_strip.Release);
                if (!_disposed)
                    _tellStrip(null);
                return;
            }

            _tellStrip(new OwnStrip(display.Id, high)); // first, so that no part sees the strip before it knows whose it is
            var reserved = await Task.Run(() => _strip.Reserve(handle, display, StripEdge.Upper, high));
            if (reserved.IsSuccess || _disposed)
                return;
            _tellStrip(null);
            _log?.Write(new DiagnosticEvent(DiagnosticLevel.Warning, "tray.strip.failed", nameof(TrayPart), "Reserve", reserved.Error!.Code));
        }
        finally
        {
            _stripSteps.Release();
        }
    }

    private void ApplyLook()
    {
        var settings = _settings.Current;
        _still = MotionPolicy.InterfaceMotionOff(settings.Appearance, SystemParameters.ClientAreaAnimation);
        _window?.SetLook(settings.Tray.Transparency, _glass.IsSolid);
        _usage?.SetLook(settings.Tray.Transparency, _glass.IsSolid);
        _flyouts?.SetLook(settings.Tray.Transparency, _glass.IsSolid);
        _viewModel?.SetStill(_still);
        _usageViewModel?.SetStill(_still);
    }

    private void OnPaneSizeChanged(object sender, SizeChangedEventArgs e)
    {
        TellWidth();
        _post(Arrange); // the other panel stands beside this one, and the open island may be in the way now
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
        if (_window is not null && IsCovered() != _covered)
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
            ShowOrDropUsage();
            ApplyLook();
            if (_disposed || (e.Previous.Tray with { Transparency = 0 } == e.Current.Tray with { Transparency = 0 } && e.Previous.Island.PreferredMonitorId == e.Current.Island.PreferredMonitorId))
                return;
            _flyouts?.Close(); // its icon goes elsewhere
            Arrange();
            TellWidth();
        });
    }

    private void Log(string id) => _log?.Write(new DiagnosticEvent(DiagnosticLevel.Information, id, nameof(TrayPart), "Switch"));
}
