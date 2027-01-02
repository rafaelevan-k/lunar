using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using Lunar.Application.Shell.Models;
using Lunar.Desktop.Shell;

namespace Lunar.Desktop.Features.Dock;

/// <summary>
/// Whether Lunar stands at the lower edge now (ADR-0051). It steps away for a window that is maximized or snapped down there, comes back when the pointer
/// rests at the very edge or the user calls it, and goes again a moment after the pointer has left. While an app fills the display nothing brings it.
/// The pointer is looked at only while it was brought back. UI thread only.
/// </summary>
internal sealed class LowerEdge : IDisposable
{
    /// <summary>The pointer has to rest at the edge this long: passing it on the way to something else is no wish.</summary>
    internal static readonly TimeSpan Rest = TimeSpan.FromMilliseconds(120);

    /// <summary>How often the pointer is looked at, and how often in a row it has to be elsewhere.</summary>
    internal static readonly TimeSpan Look = TimeSpan.FromMilliseconds(100);
    internal const int Elsewhere = 4;

    private readonly Func<PixelPoint> _pointer;
    private readonly IOneShotTimer _timer;
    private readonly Func<bool> _isHeld;
    private EdgeWindow? _edge;
    private PixelRect _display = new(0, 0, 0, 0);
    private int _height;
    private bool _covered;
    private bool _taken;
    private bool _called;
    private bool _wasUp = true;
    private int _away;
    private bool _disposed;

    /// <param name="pointer">Where the pointer is, in pixels.</param>
    /// <param name="isHeld">Something of Lunar at the edge is in use: a menu, the keyboard, a panel.</param>
    public LowerEdge(Func<PixelPoint> pointer, IOneShotTimer timer, Func<bool> isHeld)
    {
        _pointer = pointer;
        _timer = timer;
        _isHeld = isHeld;
    }

    public bool IsUp => !_covered && (!_taken || _called);

    /// <summary><see cref="IsUp"/> changed.</summary>
    public event Action? Changed;

    /// <summary>What waits for the pointer, or null while nothing has to.</summary>
    internal Window? Edge => _edge;

    /// <param name="height">How high the strip is that belongs to Lunar, from the lower edge of the display, in pixels.</param>
    /// <param name="covered">An app fills the display.</param>
    /// <param name="taken">A window reaches down to the edge.</param>
    public void Set(PixelRect display, int height, bool covered, bool taken)
    {
        if (_disposed)
            return;
        (_display, _height) = (display, height);
        // A click in the dock may have brought that window: the dock stays as long as the pointer does.
        var stays = taken && !covered && IsUp && IsInUse();
        (_covered, _taken) = (covered, taken);
        Call(taken && !covered && (_called || stays));
    }

    /// <summary>The user wants it, by the pointer or the keyboard.</summary>
    public void Call()
    {
        if (!_disposed && _taken && !_covered)
            Call(true);
    }

    public void Dispose()
    {
        if (_disposed)
            return;
        _disposed = true;
        _timer.Dispose();
        CloseEdge();
    }

    private void Call(bool called)
    {
        if (called && !_called)
            _away = 0;
        _called = called;
        if (_called)
        {
            CloseEdge();
            _timer.Schedule(Look, LookAtPointer);
        }
        else
        {
            _timer.Cancel();
            WaitAtEdge();
        }

        if (_wasUp == IsUp)
            return;
        _wasUp = IsUp;
        Changed?.Invoke();
    }

    private void LookAtPointer()
    {
        _away = IsInUse() ? 0 : _away + 1;
        if (_away >= Elsewhere)
            Call(false);
        else
            _timer.Schedule(Look, LookAtPointer);
    }

    private bool IsInUse()
    {
        var at = _pointer();
        return (at.X >= _display.X && at.X < _display.Right && at.Y >= _display.Bottom - _height && at.Y < _display.Bottom) || _isHeld();
    }

    private bool IsAtEdge()
    {
        var at = _pointer();
        return at.X >= _display.X && at.X < _display.Right && at.Y >= _display.Bottom - EdgeWindow.Pixels && at.Y < _display.Bottom;
    }

    private void WaitAtEdge()
    {
        if (_covered || !_taken)
        {
            CloseEdge();
            return;
        }

        if (_edge is null)
        {
            _edge = new EdgeWindow();
            _edge.MouseEnter += (_, _) => _timer.Schedule(Rest, () =>
            {
                if (IsAtEdge())
                    Call();
            });
            _edge.MouseLeave += (_, _) => _timer.Cancel();
        }

        _edge.Place(_display);
        _edge.Show();
    }

    private void CloseEdge()
    {
        _edge?.Close();
        _edge = null;
    }

    /// <summary>The lowest pixels of the display, as good as transparent, so that the pointer is felt there.</summary>
    private sealed class EdgeWindow : Window
    {
        public const int Pixels = 2;

        private PixelRect? _display;

        public EdgeWindow()
        {
            WindowStyle = WindowStyle.None;
            ResizeMode = ResizeMode.NoResize;
            AllowsTransparency = true;
            Background = new SolidColorBrush(Color.FromArgb(1, 0, 0, 0));
            Topmost = true;
            ShowActivated = false;
            ShowInTaskbar = false;
            Focusable = false;
            WindowStartupLocation = WindowStartupLocation.Manual;
            SourceInitialized += (_, _) => NonActivatingWindowStyle.Apply(new WindowInteropHelper(this).Handle);
            DpiChanged += (_, _) => Dispatcher.BeginInvoke(() =>
            {
                if (_display is { } display)
                    Place(display);
            });
        }

        public void Place(PixelRect display)
        {
            _display = display;
            var dpi = VisualTreeHelper.GetDpi(this);
            (Left, Top) = IslandPositionController.ToWindowOrigin(new PixelRect(display.X, display.Bottom - Pixels, display.Width, Pixels), dpi.DpiScaleX, dpi.DpiScaleY);
            (Width, Height) = (display.Width / dpi.DpiScaleX, Pixels / dpi.DpiScaleY);
        }
    }
}
