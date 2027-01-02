using System.Windows;
using Lunar.Application.Abstractions.Shell;
using Lunar.Application.Shell.Models;
using Lunar.Desktop.Glass;
using Lunar.Desktop.Shell;

namespace Lunar.Desktop.Features.Tray;

/// <summary>
/// Opens the panels of the tray, one at a time (ADR-0050, FE-83). A panel never takes the keyboard. It closes with a second click on its icon, with a click
/// anywhere else, and with the tray. Clicks are watched only while one is open, and nothing about them is kept. UI thread only.
/// </summary>
internal sealed class TrayFlyouts : IDisposable
{
    private readonly IPointerClickWatcher _clicks;
    private readonly IScreenBackdrop _backdrop;
    private readonly CaptureExclusionGuard? _capture;
    private readonly Action<Action> _post;
    private FlyoutWindow? _window;
    private TrayViewModel? _model;
    private Func<PixelRect>? _panel;

    /// <param name="clicks">Used by nobody else: it is started and stopped here.</param>
    public TrayFlyouts(IPointerClickWatcher clicks, IScreenBackdrop backdrop, CaptureExclusionGuard? capture, Action<Action> post)
    {
        ArgumentNullException.ThrowIfNull(clicks);
        ArgumentNullException.ThrowIfNull(backdrop);
        ArgumentNullException.ThrowIfNull(post);
        _clicks = clicks;
        _backdrop = backdrop;
        _capture = capture;
        _post = post;
        _clicks.Clicked += OnClicked;
    }

    /// <summary>The open panel, or null.</summary>
    internal FlyoutWindow? Window => _window;

    /// <summary>Opens the panel, or closes it when it is this one that is open.</summary>
    /// <param name="panel">The glass of the tray, in pixels: a click there is for the icons.</param>
    /// <param name="icon">What was clicked, in pixels.</param>
    public void Toggle(TrayFlyout flyout, TrayViewModel model, Func<PixelRect> panel, PixelRect icon, bool below, DisplayInfo display, int transparency, bool solid)
    {
        var same = model.OpenFlyout == flyout;
        Close();
        if (same)
            return;
        _model = model;
        _panel = panel;
        var window = new FlyoutWindow { DataContext = model };
        _capture?.Attach(window); // left out of screen copies before it is shown, or the glass would show itself
        window.Attach(new GlassBackdrop(_backdrop, window));
        window.SetLook(transparency, solid);
        window.SetContent(flyout, below);
        window.MoveTo(TrayLayout.Flyout(display, panel(), icon, below), TrayLayout.FlyoutWindowWidth);
        _window = window;
        model.ShowOpen(flyout);
        window.ShowSoftly(model.IsStill);
        _clicks.Start(); // without it the icon still closes the panel
    }

    public void Close()
    {
        if (_window is not { } window)
            return;
        _window = null;
        _clicks.Stop();
        window.Close();
        _model?.ShowOpen(null);
        _model = null;
        _panel = null;
    }

    public void SetLook(int transparency, bool solid) => _window?.SetLook(transparency, solid);

    public void Dispose()
    {
        Close();
        _clicks.Clicked -= OnClicked;
        _clicks.Dispose();
    }

    // On a thread of the watcher. Also a click on another window of Lunar is one somewhere else.
    private void OnClicked(PointerClick click) => _post(() =>
    {
        if (_window is { } window && !On(window.Glass).Contains(click.Press) && _panel?.Invoke().Contains(click.Press) == false)
            Close();
    });

    /// <summary>Where something is on the screen, in pixels.</summary>
    internal static PixelRect On(FrameworkElement element)
    {
        if (PresentationSource.FromVisual(element) is null)
            return new PixelRect(0, 0, 0, 0);
        var from = element.PointToScreen(new Point(0, 0));
        var to = element.PointToScreen(new Point(element.ActualWidth, element.ActualHeight));
        return new PixelRect((int)Math.Round(from.X), (int)Math.Round(from.Y), (int)Math.Round(to.X - from.X), (int)Math.Round(to.Y - from.Y));
    }
}
