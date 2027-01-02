using System.Runtime.CompilerServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using Lunar.Application.Abstractions.Shell;
using Lunar.Application.Settings;

namespace Lunar.Desktop.Shell;

/// <summary>
/// Keeps Lunar's windows out of screen sharing, screenshots and recordings (ADR-0019, FE-30) while the user wants that (<c>privacy.hideInScreenshots</c>).
/// The dock and the tray are always in them (ADR-0051).
/// <list type="bullet">
/// <item><see cref="Attach"/> excludes one of Lunar's own windows (the island, the reset pop-up, the Settings window) as soon as it has a
/// handle, before it is first shown, and once per handle.</item>
/// <item><see cref="StartWatching"/> covers the windows Lunar does not build itself: tooltips, the tray menu, Windows' file and folder
/// pickers and message boxes.</item>
/// </list>
/// <see cref="IsRefused"/> says truthfully when Windows refused any of it, so the Settings window can tell the user. UI thread only.
/// </summary>
public sealed class CaptureExclusionGuard : IDisposable
{
    private readonly ICaptureExclusion _exclusion;
    private readonly HashSet<nint> _excluded = [];

    // WPF gives a tooltip or a menu a window of its own that no other owns, so each is told of when it opens.
    private static readonly ConditionalWeakTable<Window, CaptureExclusionGuard> Kept = [];

    private IDisposable? _watch;
    private SettingsService? _settings;
    private Action<Action>? _post;
    private bool _hides = true;
    private bool _disposed;

    static CaptureExclusionGuard()
    {
        EventManager.RegisterClassHandler(typeof(System.Windows.Controls.ToolTip), System.Windows.Controls.ToolTip.OpenedEvent,
            new RoutedEventHandler((sender, _) => OnPopupOpened((System.Windows.Controls.ToolTip)sender, ((System.Windows.Controls.ToolTip)sender).PlacementTarget)));
        EventManager.RegisterClassHandler(typeof(System.Windows.Controls.ContextMenu), System.Windows.Controls.ContextMenu.OpenedEvent,
            new RoutedEventHandler((sender, _) => OnPopupOpened((System.Windows.Controls.ContextMenu)sender, ((System.Windows.Controls.ContextMenu)sender).PlacementTarget)));
    }

    internal CaptureExclusionGuard(ICaptureExclusion exclusion)
    {
        ArgumentNullException.ThrowIfNull(exclusion);
        _exclusion = exclusion;
    }

    /// <summary>True once Windows has refused to hide any Lunar window, or the watcher could not start.</summary>
    internal bool IsRefused { get; private set; }

    /// <summary>Raised when <see cref="IsRefused"/> becomes true.</summary>
    internal event Action? Changed;

    /// <summary>Starts the process-wide watcher. Call once, before any window is created.</summary>
    internal void StartWatching()
    {
        if (_disposed || _watch is not null)
            return;
        var watch = _exclusion.ExcludeEveryNewWindow();
        if (watch.IsSuccess)
            _watch = watch.Value;
        else
            Refused();
    }

    /// <summary>Does what the setting says, now and whenever it changes. Call once, before any window is created; until then everything is left out.</summary>
    internal void Follow(SettingsService settings, Action<Action> post)
    {
        ArgumentNullException.ThrowIfNull(settings);
        ArgumentNullException.ThrowIfNull(post);
        if (_disposed || _settings is not null)
            return;
        (_settings, _post) = (settings, post);
        settings.Changed += OnSettingsChanged;
        ApplyChoice();
    }

    /// <summary>This window with its tooltips and menus is always in screenshots, recordings and screen sharing.</summary>
    internal void KeepVisible(Window window)
    {
        ArgumentNullException.ThrowIfNull(window);
        Kept.AddOrUpdate(window, this);
        void Include(object? sender, EventArgs e)
        {
            window.SourceInitialized -= Include;
            _exclusion.Include(new WindowInteropHelper(window).Handle); // the adapter logs a refusal: then it is missing there, and nothing else
        }

        if (new WindowInteropHelper(window).Handle != 0)
            Include(null, EventArgs.Empty);
        else
            window.SourceInitialized += Include;
    }

    /// <summary>Excludes the window now if it has a handle, otherwise the moment it gets one (before it is shown).</summary>
    internal void Attach(Window window)
    {
        ArgumentNullException.ThrowIfNull(window);
        if (_disposed)
            return;

        var handle = new WindowInteropHelper(window).Handle;
        if (handle != 0)
            Apply(window, handle);
        else
            window.SourceInitialized += OnSourceInitialized;
    }

    public void Dispose()
    {
        if (_disposed)
            return;
        _disposed = true;
        if (_settings is not null)
            _settings.Changed -= OnSettingsChanged;
        _watch?.Dispose();
        _watch = null;
    }

    private static void OnPopupOpened(Visual popup, UIElement? target)
    {
        if (target is not null && Window.GetWindow(target) is { } window && Kept.TryGetValue(window, out var guard) && PresentationSource.FromVisual(popup) is HwndSource source)
            guard._exclusion.Include(source.Handle);
    }

    private void OnSettingsChanged(object? sender, SettingsChangedEventArgs e) => _post!(ApplyChoice);

    private void ApplyChoice()
    {
        if (_disposed || _settings!.Current.Privacy.HideInScreenshots is var hides && hides == _hides)
            return;
        _hides = hides;
        if (_exclusion.SetHiding(hides).IsFailure && hides)
            Refused();
    }

    private void OnSourceInitialized(object? sender, EventArgs e)
    {
        var window = (Window)sender!;
        window.SourceInitialized -= OnSourceInitialized;
        Apply(window, new WindowInteropHelper(window).Handle);
    }

    private void Apply(Window window, nint handle)
    {
        if (!_hides || !_excluded.Add(handle))
            return; // once per handle; a later change of the choice reaches every open window

        // Windows may hand the same number to a later window once this one is gone.
        void OnClosed(object? sender, EventArgs e)
        {
            window.Closed -= OnClosed;
            _excluded.Remove(handle);
        }

        window.Closed += OnClosed;
        if (_exclusion.Exclude(handle).IsFailure)
            Refused(); // the adapter has logged the code
    }

    private void Refused()
    {
        if (IsRefused)
            return;
        IsRefused = true;
        Changed?.Invoke();
    }
}
