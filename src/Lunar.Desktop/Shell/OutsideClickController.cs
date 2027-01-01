using System.ComponentModel;
using System.Windows;
using System.Windows.Input;
using Lunar.Application.Abstractions.Shell;
using Lunar.Application.Settings;
using Lunar.Application.Shell;
using Lunar.Application.Shell.Models;

namespace Lunar.Desktop.Shell;

/// <summary>
/// Closes the open island when the user clicks somewhere else (ADR-0030, FE-43), if <c>appearance.autoCollapse</c> is on.
/// <list type="bullet">
/// <item>The click watcher runs only while the island is fully open, visible and the setting is on. It stops at the first step of closing.</item>
/// <item>An outside click asks the state machine for a collapse; it happens after 300 ms unless the user presses back inside or a guard holds.</item>
/// <item>Keyboard focus inside the island is one of those guards. Clicking another app takes the focus away first, so typing in Notes does not
/// keep the island open; the on-screen keyboard takes no focus, so using it does.</item>
/// <item>A notification's card closes by itself and the user is working elsewhere meanwhile, so it is left alone (ADR-0045).</item>
/// <item>A watcher that cannot start leaves the island open; the adapter has logged it, and the next opening tries again.</item>
/// </list>
/// UI thread only, except the watcher's event, which is marshalled through <c>post</c>. Nothing about a click is kept or logged.
/// </summary>
internal sealed class OutsideClickController : IDisposable
{
    /// <summary>A timer can fire a few milliseconds before the clock agrees; the collapse is then tried again this many times.</summary>
    private const int MaxEarlyTicks = 5;
    private static readonly TimeSpan EarlyTickRetry = TimeSpan.FromMilliseconds(20);
    private static readonly PixelRect Nowhere = new(0, 0, 0, 0);

    private readonly IslandWindow _window;
    private readonly IslandViewModel _island;
    private readonly IPointerClickWatcher _watcher;
    private readonly SettingsService _settings;
    private readonly IslandGuardSet.Source _focus;
    private readonly IOneShotTimer _timer;
    private readonly Action<Action> _post;
    private bool _running;
    private bool _disposed;

    public OutsideClickController(IslandWindow window, IslandViewModel island, IPointerClickWatcher watcher, SettingsService settings,
        IslandGuardSet guards, IOneShotTimer timer, Action<Action> post)
    {
        ArgumentNullException.ThrowIfNull(window);
        ArgumentNullException.ThrowIfNull(island);
        ArgumentNullException.ThrowIfNull(watcher);
        ArgumentNullException.ThrowIfNull(settings);
        ArgumentNullException.ThrowIfNull(guards);
        ArgumentNullException.ThrowIfNull(timer);
        ArgumentNullException.ThrowIfNull(post);
        _window = window;
        _island = island;
        _watcher = watcher;
        _settings = settings;
        _focus = guards.AddSource();
        _timer = timer;
        _post = post;

        _watcher.Clicked += OnClicked;
        _island.PropertyChanged += OnIslandChanged;
        _settings.Changed += OnSettingsChanged;
        _window.IsVisibleChanged += OnVisibleChanged;
        _window.IsKeyboardFocusWithinChanged += OnFocusChanged;
        _window.PreviewMouseDown += OnPressedInside;
        ReportFocus();
        Follow();
    }

    public void Dispose()
    {
        if (_disposed)
            return;
        _disposed = true;
        _watcher.Clicked -= OnClicked;
        _island.PropertyChanged -= OnIslandChanged;
        _settings.Changed -= OnSettingsChanged;
        _window.IsVisibleChanged -= OnVisibleChanged;
        _window.IsKeyboardFocusWithinChanged -= OnFocusChanged;
        _window.PreviewMouseDown -= OnPressedInside;
        Follow();
        _focus.Dispose();
        _timer.Dispose();
    }

    private void OnIslandChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(IslandViewModel.IsExpanded) or nameof(IslandViewModel.Card))
            Follow();
    }

    private void OnSettingsChanged(object? sender, SettingsChangedEventArgs e)
    {
        if (e.Previous.Appearance.AutoCollapse != e.Current.Appearance.AutoCollapse)
            _post(Follow);
    }

    private void OnVisibleChanged(object sender, DependencyPropertyChangedEventArgs e) => Follow();

    private void OnFocusChanged(object sender, DependencyPropertyChangedEventArgs e) => ReportFocus();

    private void ReportFocus() => _focus.Set(new IslandGuards { FocusInside = _window.IsKeyboardFocusWithin });

    // The user came back before the island closed.
    private void OnPressedInside(object sender, MouseButtonEventArgs e) => CancelPending();

    private void Follow()
    {
        var run = !_disposed && _island.IsExpanded && _island.Card != IslandActivity.Notification && _window.IsVisible && _settings.Current.Appearance.AutoCollapse;
        if (run == _running)
            return;

        if (run)
        {
            _running = _watcher.Start().IsSuccess;
            return;
        }

        _running = false;
        _watcher.Stop();
        CancelPending();
    }

    // Raised on the watcher's own thread.
    private void OnClicked(PointerClick click) => _post(() => Consider(click));

    private void Consider(PointerClick click)
    {
        if (_running && click.IsOutside(_window.Outline() ?? Nowhere) && _island.OutsideClick())
            _timer.Schedule(IslandStateOptions.Default.OutsideClickDelay, () => CloseWhenDue(MaxEarlyTicks));
    }

    private void CloseWhenDue(int retries)
    {
        if (_island.CollapseIfDue() || !_island.IsAutoCollapsePending)
            return; // closed, or dropped by a guard

        if (retries > 0)
            _timer.Schedule(EarlyTickRetry, () => CloseWhenDue(retries - 1));
        else
            CancelPending(); // the clock was set back; never wait on it
    }

    private void CancelPending()
    {
        _timer.Cancel();
        _island.CancelAutoCollapse();
    }
}
