using System.Windows;
using System.Windows.Media;

namespace Lunar.Desktop.Shell;

/// <summary>
/// Puts a window of Lunar back when somebody else has moved it (ADR-0050): Windows pushes every window down when a strip at the upper edge is kept free,
/// also those that belong there. UI thread only.
/// </summary>
internal sealed class PlaceKeeper
{
    private readonly Window _window;
    private readonly Action _again;
    private (double Left, double Top)? _wanted;
    private bool _moving;
    private bool _asked;

    /// <param name="again">Places the window again, with <see cref="MoveTo"/>.</param>
    public PlaceKeeper(Window window, Action again)
    {
        _window = window;
        _again = again;
        window.LocationChanged += OnLocationChanged;
    }

    /// <summary>In units of the window.</summary>
    public void MoveTo(double left, double top)
    {
        _wanted = (left, top);
        _moving = true;
        try
        {
            if (_window.Left != left)
                _window.Left = left;
            if (_window.Top != top)
                _window.Top = top;
        }
        finally
        {
            _moving = false;
        }
    }

    public void LetGo()
    {
        _wanted = null;
        _window.LocationChanged -= OnLocationChanged;
    }

    // WPF tells of a move in whole pixels, so less than one is no move.
    private bool IsAway()
    {
        if (_wanted is not { } wanted)
            return false;
        var dpi = VisualTreeHelper.GetDpi(_window);
        return Math.Abs(_window.Left - wanted.Left) * dpi.DpiScaleX >= 1 || Math.Abs(_window.Top - wanted.Top) * dpi.DpiScaleY >= 1;
    }

    private void OnLocationChanged(object? sender, EventArgs e)
    {
        if (_moving || _asked || !IsAway())
            return;
        _asked = true;
        _window.Dispatcher.BeginInvoke(() =>
        {
            _asked = false;
            if (IsAway())
                _again();
        });
    }
}
