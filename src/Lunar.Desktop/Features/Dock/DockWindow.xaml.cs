using System.Windows;
using System.Windows.Interop;
using Lunar.Application.Shell.Models;
using Lunar.Desktop.Glass;
using Lunar.Desktop.Shell;

namespace Lunar.Desktop.Features.Dock;

/// <summary>
/// The dock's window (ADR-0049, FE-71). Window mechanics only: it is placed where <see cref="DockPart"/> says, draws the glass and never takes the
/// keyboard by itself.
/// </summary>
public partial class DockWindow : Window
{
    private const int WmMouseActivate = 0x0021;
    private const int NoActivate = 3;

    private GlassBackdrop? _behind;
    private HwndSource? _source;
    private bool _solid;

    public DockWindow()
    {
        InitializeComponent();
        Height = DockLayout.WindowHeight;
        SourceInitialized += OnSourceInitialized;
        LocationChanged += (_, _) => FollowBehind();
        SizeChanged += (_, _) => FollowBehind();
        IsVisibleChanged += (_, _) => FollowBehind();
        DpiChanged += (_, _) => FollowBehind();
        Closed += OnClosed;
    }

    /// <summary>The widest the glass may get.</summary>
    internal double MaxPaneWidth
    {
        get => Pane.MaxWidth;
        set => Pane.MaxWidth = value;
    }

    internal GlassPane Glass => Pane;

    /// <summary>The width the window needs for the glass as it is now and the room around it.</summary>
    internal double WantedWidth()
    {
        Pane.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
        return Math.Ceiling(Pane.DesiredSize.Width) + (2 * DockLayout.Room);
    }

    /// <summary>Where the picture behind the glass comes from. Call once; the window disposes it.</summary>
    internal void Attach(GlassBackdrop behind)
    {
        _behind = behind;
        Pane.Behind = behind;
        FollowBehind();
    }

    internal void SetLook(int transparency, bool solid)
    {
        _solid = solid;
        Pane.IsSolid = solid;
        Pane.Transparency = transparency;
        FollowBehind();
    }

    internal void MoveTo(PixelRect rect, double width)
    {
        if (Width != width)
            Width = width;
        var dpi = System.Windows.Media.VisualTreeHelper.GetDpi(this);
        var (left, top) = IslandPositionController.ToWindowOrigin(rect, dpi.DpiScaleX, dpi.DpiScaleY);
        if (Left != left)
            Left = left;
        if (Top != top)
            Top = top;
        FollowBehind();
    }

    // All of the strip the glass can be in, so the picture stays the same one while the glass gets wider or narrower.
    private void FollowBehind()
    {
        if (_behind is null)
            return;
        if (!IsVisible || _solid)
            _behind.Pause();
        else
            _behind.Follow(new Rect(0, ActualHeight - DockLayout.Below - DockLayout.PaneHeight, ActualWidth, DockLayout.PaneHeight), GlassLook.Blur(Pane.Transparency));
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
        _source?.RemoveHook(OnMessage);
        Pane.Behind = null;
        _behind?.Dispose();
        _behind = null;
    }
}
