using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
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
