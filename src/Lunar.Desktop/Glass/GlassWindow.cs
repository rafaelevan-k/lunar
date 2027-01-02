using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using Lunar.Application.Shell.Models;
using Lunar.Desktop.Shell;

namespace Lunar.Desktop.Glass;

/// <summary>
/// A window of Lunar that is a pane of glass over the desktop (ADR-0049): the dock and the tray. It stands where its owner says, follows what is behind
/// it only while it can be seen and is glass, and never takes the keyboard by itself.
/// </summary>
public abstract class GlassWindow : Window
{
    private const int WmMouseActivate = 0x0021;
    private const int NoActivate = 3;

    private readonly PlaceKeeper _keeper;
    private GlassBackdrop? _behind;
    private HwndSource? _source;
    private bool _solid;
    private bool _isUp;
    private bool _slidAway;
    private TranslateTransform? _slide;
    private int _turn;
    private (PixelRect Rect, double Width)? _place;

    protected GlassWindow()
    {
        _keeper = new PlaceKeeper(this, PlaceAgainNow);
        SourceInitialized += OnSourceInitialized;
        LocationChanged += (_, _) => FollowBehind();
        SizeChanged += (_, _) => FollowBehind();
        IsVisibleChanged += (_, _) => FollowBehind();
        DpiChanged += (_, _) => PlaceAgain();
        Closed += OnClosed;
    }

    /// <summary>The pane.</summary>
    internal abstract GlassPane Glass { get; }

    /// <summary>The part of the window that the pane can be in, in units of the window. The larger it is, the seldomer another picture is needed.</summary>
    private protected abstract Rect GlassArea { get; }

    /// <summary>Where the picture behind the glass comes from. Call once; the window disposes it.</summary>
    internal void Attach(GlassBackdrop behind)
    {
        _behind = behind;
        Glass.Behind = behind;
        FollowBehind();
    }

    internal void SetLook(int transparency, bool solid)
    {
        _solid = solid;
        Glass.IsSolid = solid;
        Glass.Transparency = transparency;
        FollowBehind();
    }

    /// <param name="rect">In pixels.</param>
    /// <param name="width">The same width in units of the window.</param>
    internal void MoveTo(PixelRect rect, double width)
    {
        _place = (rect, width);
        if (Width != width)
            Width = width;
        var dpi = VisualTreeHelper.GetDpi(this);
        var (left, top) = IslandPositionController.ToWindowOrigin(rect, dpi.DpiScaleX, dpi.DpiScaleY);
        _keeper.MoveTo(left, top);
        FollowBehind();
    }

    /// <summary>It is there or on its way; false while it slides away too.</summary>
    internal bool IsUp => _isUp;

    /// <summary>Shows it, or brings it back from below the edge that it slid behind.</summary>
    internal void Appear(bool still)
    {
        if (_isUp)
            return;
        _isUp = true;
        var from = IsVisible ? _slide?.Y ?? 0 : _slidAway && !still ? Depth : 0;
        _slidAway = false;
        Slide(from, 0, still, 240, EasingMode.EaseOut, Glass.Aim);
        Show();
    }

    /// <summary>Takes it away: at once, or behind the lower edge of the display.</summary>
    internal void Vanish(bool still)
    {
        if (!_isUp && (!still || !IsVisible))
        {
            _slidAway |= !still;
            return;
        }

        _isUp = false;
        _slidAway = !still;
        if (still || !IsVisible)
        {
            Slide(0, 0, still: true, 0, EasingMode.EaseIn, null);
            Hide();
            return;
        }

        Slide(_slide?.Y ?? 0, Depth, still: false, 200, EasingMode.EaseIn, Hide);
    }

    // From where the glass stands down to the edge of the window, which is the edge of the display.
    private double Depth => ActualHeight - GlassArea.Top;

    private void Slide(double from, double to, bool still, int milliseconds, EasingMode easing, Action? then)
    {
        if (_slide is null)
        {
            if (from == to)
                return;
            _slide = new TranslateTransform();
            ((UIElement)Content).RenderTransform = _slide;
        }

        var turn = ++_turn;
        _slide.BeginAnimation(TranslateTransform.YProperty, null);
        _slide.Y = from;
        if (still || from == to)
        {
            _slide.Y = to;
            then?.Invoke();
            return;
        }

        var slide = new DoubleAnimation(from, to, TimeSpan.FromMilliseconds(milliseconds)) { EasingFunction = new CubicEase { EasingMode = easing } };
        slide.Completed += (_, _) =>
        {
            if (turn != _turn || _source is null)
                return; // it turned round, or the window was closed
            _slide.BeginAnimation(TranslateTransform.YProperty, null);
            _slide.Y = to;
            then?.Invoke();
        };
        _slide.BeginAnimation(TranslateTransform.YProperty, slide);
    }

    // On a display with another scale: what was set before was worked out with the old one, and Windows has moved the window after that.
    internal void PlaceAgain() => Dispatcher.BeginInvoke(PlaceAgainNow);

    private void PlaceAgainNow()
    {
        if (_source is not null && _place is { } place)
            MoveTo(place.Rect, place.Width);
        FollowBehind();
    }

    private protected void FollowBehind()
    {
        if (_behind is null)
            return;
        if (!IsVisible || _solid)
            _behind.Pause();
        else
            _behind.Follow(GlassArea, GlassLook.Blur(Glass.Transparency));
    }

    private void OnSourceInitialized(object? sender, EventArgs e)
    {
        var handle = new WindowInteropHelper(this).Handle;
        NonActivatingWindowStyle.Apply(handle);
        _source = HwndSource.FromHwnd(handle);
        _source?.AddHook(OnMessage);
    }

    private static IntPtr OnMessage(IntPtr hwnd, int message, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (message != WmMouseActivate)
            return IntPtr.Zero;
        handled = true;
        return NoActivate;
    }

    private void OnClosed(object? sender, EventArgs e)
    {
        _keeper.LetGo();
        _source?.RemoveHook(OnMessage);
        _source = null;
        Glass.Behind = null;
        _behind?.Dispose();
        _behind = null;
    }
}
