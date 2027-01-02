using System.Windows;
using Lunar.Application.Abstractions.Diagnostics;
using Lunar.Application.Abstractions.Shell;
using Lunar.Application.Abstractions.System;
using Lunar.Application.Dock;
using Lunar.Application.Settings;
using Lunar.Application.Settings.Models;
using Lunar.Application.Shell;
using Lunar.Application.Shell.Models;
using Lunar.Desktop.Glass;
using Lunar.Desktop.Shell;

namespace Lunar.Desktop.Features.Dock;

/// <summary>The Windows taskbar as the dock needs it: away while the dock is there.</summary>
internal interface ITaskbarAway
{
    /// <summary>True once it is away.</summary>
    bool IsAway { get; }

    /// <summary>Away from this display; on the others it only hides itself and still comes at its edge. Call again when the dock moved.</summary>
    Task StepAsideAsync(PixelRect display);

    Task ComeBackAsync();

    /// <summary>It came back although nobody asked for it. Raised on any thread.</summary>
    event Action? Lost;
}

internal sealed class TaskbarAway(TaskbarHold hold) : ITaskbarAway
{
    public bool IsAway => hold.IsHeld;

    public Task StepAsideAsync(PixelRect display) => hold.HoldAsync(display);

    public Task ComeBackAsync() => hold.LetGoAsync();

    public event Action? Lost
    {
        add => hold.Lost += value;
        remove => hold.Lost -= value;
    }
}

/// <summary>
/// The dock from its switch to its last trace (ADR-0049, FE-71): while it is on there is a window and the Windows taskbar is away; while it is off there is
/// nothing. It follows the setting and the displays, and steps away for an app that fills the display and for maximized windows (ADR-0051), which have all
/// of the display: no strip is reserved. UI thread only, except where it says so.
/// With several displays it stands on the one that Lunar is shown on; on the others the Windows taskbar hides itself and comes at its edge (FE-77).
/// </summary>
internal sealed class DockPart : IDisposable
{
    private readonly SettingsService _settings;
    private readonly IWindowEnvironment _environment;
    private readonly IFullscreenMonitor _fullscreen;
    private readonly ITaskbarAway _taskbar;
    private readonly IScreenBackdrop _backdrop;
    private readonly GlassPolicy _glass;
    private readonly Func<DockViewModel> _model;
    private readonly IGlobalShortcut? _shortcut;
    private readonly IForegroundReturn? _previous;
    private readonly Func<CancellationToken, Task> _prepare;
    private readonly CaptureExclusionGuard? _capture;
    private readonly Action<Action> _post;
    private readonly IDiagnosticLog? _log;
    private readonly SemaphoreSlim _steps = new(1, 1);
    private readonly CancellationTokenSource _lifetime = new();
    private DockWindow? _window;
    private DockViewModel? _viewModel;
    private readonly Func<PixelPoint> _pointer;
    private readonly IOneShotTimer _edgeTimer;
    private LowerEdge? _edge;
    private bool _still;
    private double _beside;
    private bool _started;
    private bool _disposed;

    /// <param name="prepare">Done before the taskbar goes away for the first time: what is only known while it is there.</param>
    public DockPart(SettingsService settings, IWindowEnvironment environment, IFullscreenMonitor fullscreen, ITaskbarAway taskbar,
        IScreenBackdrop backdrop, GlassPolicy glass, Func<DockViewModel> model, Func<CancellationToken, Task> prepare, CaptureExclusionGuard? capture,
        Action<Action> post, IDiagnosticLog? log = null, IGlobalShortcut? shortcut = null, IForegroundReturn? previous = null,
        Func<PixelPoint>? pointer = null, IOneShotTimer? edgeTimer = null)
    {
        ArgumentNullException.ThrowIfNull(settings);
        ArgumentNullException.ThrowIfNull(environment);
        ArgumentNullException.ThrowIfNull(fullscreen);
        ArgumentNullException.ThrowIfNull(taskbar);
        ArgumentNullException.ThrowIfNull(backdrop);
        ArgumentNullException.ThrowIfNull(glass);
        ArgumentNullException.ThrowIfNull(model);
        ArgumentNullException.ThrowIfNull(prepare);
        ArgumentNullException.ThrowIfNull(post);
        _settings = settings;
        _environment = environment;
        _fullscreen = fullscreen;
        _taskbar = taskbar;
        _backdrop = backdrop;
        _glass = glass;
        _model = model;
        _prepare = prepare;
        _capture = capture;
        _post = post;
        _log = log;
        _shortcut = shortcut;
        _previous = previous;
        _pointer = pointer ?? (() => new PixelPoint(System.Windows.Forms.Cursor.Position.X, System.Windows.Forms.Cursor.Position.Y));
        _edgeTimer = edgeTimer ?? new DispatcherOneShotTimer();
    }

    /// <summary>Moves the keyboard into the dock; registered only while the dock is on. Settings names it.</summary>
    public static readonly Shortcut Keys = ShortcutRules.Parse("Ctrl+Alt+D")!;

    /// <summary>The dock's window, or null while it is off.</summary>
    internal DockWindow? Window => _window;

    /// <summary>What decides whether the dock is there, or null while it is off.</summary>
    internal LowerEdge? Edge => _edge;

    /// <summary>The dock has stepped away from the lower edge, and what stands beside it there goes along.</summary>
    internal bool IsAway => _edge is { IsUp: false };

    /// <summary><see cref="IsAway"/> changed. UI thread.</summary>
    internal event Action? EdgeChanged;

    /// <summary>Something beside the dock is in use, so that both stay.</summary>
    internal Func<bool>? IsNeighbourInUse { get; set; }

    /// <summary>The Windows taskbar went away or came back. UI thread.</summary>
    internal event Action? TaskbarMoved;

    /// <summary>The dock was switched off and nothing of it is left. UI thread.</summary>
    internal event Action? Gone;

    /// <summary>The width that the tray takes at the right of the strip of the dock, in units of the window; 0 for none.</summary>
    internal double Beside
    {
        get => _beside;
        set
        {
            if (_beside == value)
                return;
            _beside = value;
            Place();
        }
    }

    /// <summary>The last change of the switch has been carried out; for tests.</summary>
    internal Task Settled { get; private set; } = Task.CompletedTask;

    /// <summary>Call once, after a taskbar that an earlier run left away was put back.</summary>
    public void Start()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (_started)
            return;
        _started = true;
        _settings.Changed += OnSettingsChanged;
        Settled = SwitchAsync();
    }

    /// <summary>The window goes. The taskbar is the business of whoever closes Lunar.</summary>
    public void Dispose()
    {
        if (_disposed)
            return;
        _disposed = true;
        _settings.Changed -= OnSettingsChanged;
        _lifetime.Cancel();
        CloseWindow();
        _edgeTimer.Dispose();
        _lifetime.Dispose();
    }

    // One change after the other; what counts is the setting at the time.
    private async Task SwitchAsync()
    {
        await _steps.WaitAsync();
        try
        {
            var on = _settings.Current.Dock.Enabled;
            if (_disposed || on == _window is not null)
                return;
            if (on)
                await TurnOnAsync();
            else
                await TurnOffAsync();
        }
        catch (OperationCanceledException)
        {
            // Lunar is closing
        }
        finally
        {
            _steps.Release();
        }
    }

    private async Task TurnOnAsync()
    {
        await _prepare(_lifetime.Token);
        if (_disposed)
            return;
        _viewModel = _model();
        _window = new DockWindow { DataContext = _viewModel, Previous = _previous };
        _capture?.KeepVisible(_window); // in screenshots, whatever the user chose for the island (ADR-0051)
        _window.Attach(new GlassBackdrop(_backdrop, _window));
        _viewModel.Places.CollectionChanged += OnPlacesChanged;
        _glass.Changed += ApplyLook;
        _environment.DisplaysChanged += OnDisplaysChanged;
        _environment.Start(); // harmless when it already runs, as below
        _fullscreen.Changed += OnFullscreenChanged;
        _taskbar.Lost += OnTaskbarLost;
        _fullscreen.Start(); // harmless when it already runs; a failure is logged by the adapter
        ApplyLook();
        Place();
        _viewModel.Start();
        _edge = new LowerEdge(_pointer, _edgeTimer, () => _window?.IsInUse == true || IsNeighbourInUse?.Invoke() == true);
        _edge.Changed += OnEdgeChanged;
        if (!IsCovered() && !IsTaken())
            _window.Appear(still: true);
        LookWhatCovers();
        ApplyLook(); // the row exists only once the window was laid out
        Log("dock.on", "TurnOn");
        await ListenAsync();
        if (_disposed || _window is null)
            return;

        var display = Display().Bounds;
        await Task.Run(() => _taskbar.StepAsideAsync(display));
        if (_disposed || _window is null)
            return;
        TaskbarMoved?.Invoke();
        await FollowAsync(); // the displays may have changed meanwhile
    }

    // The dock stands on another display, or the same one has another size: the taskbar steps aside there.
    private async Task FollowAsync()
    {
        if (_window is null)
            return;
        Place();
        LookWhatCovers();
        if (!_taskbar.IsAway)
            return;
        var display = Display().Bounds;
        await Task.Run(() => _taskbar.StepAsideAsync(display));
        if (_disposed || _window is null)
            return;
        if (!_taskbar.IsAway)
            Place(); // it stayed there: above it
        LookWhatCovers();
    }

    // Keys that Lunar uses for something else, or another app holds, are left alone: the dock works without them.
    private async Task ListenAsync()
    {
        var settings = _settings.Current;
        if (_shortcut is null || Keys == ShortcutRules.Parse(settings.Translate.Shortcut) || (settings.Island.OpenShortcutEnabled && Keys == ShortcutRules.Parse(settings.Island.OpenShortcut)))
            return;
        _shortcut.Pressed += OnShortcut;
        var registered = await _shortcut.RegisterAsync(Keys, _lifetime.Token);
        if (registered.IsFailure)
            _log?.Write(new DiagnosticEvent(DiagnosticLevel.Information, "dock.shortcut.unavailable", nameof(DockPart), "Register", registered.Error!.Code));
    }

    private void OnShortcut() => _post(() =>
    {
        _edge?.Call();
        if (_edge is { IsUp: true })
            _window?.TakeKeyboard();
    });

    private async Task TurnOffAsync()
    {
        CloseWindow();
        await Task.Run(_taskbar.ComeBackAsync);
        if (!_disposed)
            TaskbarMoved?.Invoke();
        Gone?.Invoke();
        Log("dock.off", "TurnOff");
    }

    private void CloseWindow()
    {
        if (_window is not { } window)
            return;
        _window = null;
        if (_shortcut is not null)
        {
            _shortcut.Pressed -= OnShortcut;
            _shortcut.Unregister();
        }

        _glass.Changed -= ApplyLook;
        _environment.DisplaysChanged -= OnDisplaysChanged;
        _fullscreen.Changed -= OnFullscreenChanged;
        _taskbar.Lost -= OnTaskbarLost;
        if (_viewModel is { } model)
            model.Places.CollectionChanged -= OnPlacesChanged;
        if (_edge is { } edge)
        {
            _edge = null;
            edge.Changed -= OnEdgeChanged;
            edge.Dispose();
        }

        window.Close();
        _viewModel?.Dispose();
        _viewModel = null;
    }

    private void ApplyLook()
    {
        var settings = _settings.Current;
        _still = MotionPolicy.InterfaceMotionOff(settings.Appearance, SystemParameters.ClientAreaAnimation);
        _window?.SetLook(settings.Dock.Transparency, _glass.IsSolid);
        _window?.SetMotion(settings.Dock.Magnify, _still);
    }

    // The window has the width of the row at rest and room for what grows, so it stays where it is while icons grow.
    private void OnPlacesChanged(object? sender, System.Collections.Specialized.NotifyCollectionChangedEventArgs e)
    {
        if (e.Action != System.Collections.Specialized.NotifyCollectionChangedAction.Move)
            Place();
    }

    private void Place()
    {
        if (_window is null)
            return;
        var display = Display();
        _viewModel!.Capacity = DockLayout.Capacity(display, _beside);
        var width = _window.WantedWidth();
        _window.MoveTo(DockLayout.Place(display, width, _beside, overTaskbar: !_taskbar.IsAway), width);
    }

    private DisplayInfo Display()
    {
        var displays = _environment.GetDisplays();
        if (displays.IsSuccess && IslandPlacement.SelectDisplay(displays.Value, _settings.Current.Island.PreferredMonitorId) is { IsSuccess: true } selected)
            return selected.Value;
        return DisplayInfo.Fallback;
    }

    private bool IsCovered() => _fullscreen.IsFullscreen(Display().Id) is { IsSuccess: true, Value: true };

    private bool IsTaken() => _fullscreen.IsLowerEdgeTaken(Display().Id) is { IsSuccess: true, Value: true };

    private void OnFullscreenChanged() => _post(LookWhatCovers);

    private void LookWhatCovers()
    {
        if (_edge is null)
            return;
        var display = Display();
        // Above a taskbar that stays, what belongs to the dock begins higher.
        var height = DockLayout.StripHeight(display) + (_taskbar.IsAway ? 0 : display.Bounds.Bottom - display.WorkArea.Bottom);
        _edge.Set(display.Bounds, height, IsCovered(), IsTaken());
    }

    private void OnEdgeChanged()
    {
        if (_window is null || _edge is not { } edge)
            return;
        if (edge.IsUp)
        {
            _window.Appear(_still);
            ApplyLook(); // it may not have been laid out before
        }
        else
        {
            _window.Vanish(still: _still || IsCovered());
        }

        EdgeChanged?.Invoke();
    }

    // The dock then stands above the taskbar.
    private void OnTaskbarLost() => _post(() =>
    {
        if (_window is null)
            return;
        TaskbarMoved?.Invoke();
        Place();
        LookWhatCovers();
    });

    private void OnDisplaysChanged() => _post(() => _ = FollowAsync());

    private void OnSettingsChanged(object? sender, SettingsChangedEventArgs e)
    {
        if (e.Previous.Dock == e.Current.Dock && e.Previous.Appearance == e.Current.Appearance && e.Previous.Island.PreferredMonitorId == e.Current.Island.PreferredMonitorId)
            return;
        _post(() =>
        {
            if (_disposed)
                return;
            if (e.Previous.Dock.Enabled != e.Current.Dock.Enabled)
                Settled = SwitchAsync();
            ApplyLook();
            if (e.Previous.Island.PreferredMonitorId != e.Current.Island.PreferredMonitorId)
            {
                _ = FollowAsync();
            }
        });
    }

    private void Log(string id, string operation) => _log?.Write(new DiagnosticEvent(DiagnosticLevel.Information, id, nameof(DockPart), operation));
}
