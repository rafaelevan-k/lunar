using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Animation;

namespace Lunar.Desktop.Shell;

/// <summary>
/// The colour of the music behind the open island's content (ADR-0044): black at the top, where the eyes' lids and the Notch's edge are, and the
/// picture's darkened colour at the bottom. It keeps the content's full size and only its opacity and its clip follow a movement, so a frame costs
/// no drawing. <see cref="IslandWindow"/> decides when it is seen. Use on the UI thread.
/// </summary>
internal sealed class IslandGlow : FrameworkElement
{
    /// <summary>How long one colour takes to become another.</summary>
    internal static readonly TimeSpan FadeTime = TimeSpan.FromSeconds(0.4);

    /// <summary>How strong the colour is on glass, so that what is behind still shows.</summary>
    internal const byte GlassAlpha = 0xA0;

    private readonly GradientStop _top = new(Colors.Black, 0);
    private readonly GradientStop _strip = new(Colors.Black, 0);
    private readonly GradientStop _bottom = new(Colors.Black, 1);
    private readonly LinearGradientBrush _brush;
    private int _fade;
    private bool _glass;

    public IslandGlow()
    {
        IsHitTestVisible = false;
        Visibility = Visibility.Collapsed;
        _brush = new LinearGradientBrush { StartPoint = new Point(0, 0), EndPoint = new Point(0, 1), Opacity = 0 };
        _brush.GradientStops.Add(_top);
        _brush.GradientStops.Add(_strip);
        _brush.GradientStops.Add(_bottom);
    }

    /// <summary>The colour at the bottom, or the one it is fading to; null for black.</summary>
    internal Color? Tint { get; private set; }

    /// <summary>The colour at the bottom now, also in the middle of a fade.</summary>
    internal Color Bottom => _bottom.Color;

    /// <summary>One colour is still becoming another.</summary>
    internal bool IsFading { get; private set; }

    /// <summary>The island is glass: nothing at the top instead of black, and the colour lets the glass through (FE-78).</summary>
    internal bool IsGlass
    {
        get => _glass;
        set
        {
            if (_glass == value)
                return;
            _glass = value;
            _top.Color = _strip.Color = Nothing;
            SetTint(Tint, animate: false);
        }
    }

    private Color Nothing => _glass ? Colors.Transparent : Colors.Black;

    /// <summary>A fade ended.</summary>
    internal event EventHandler? Faded;

    /// <summary>How far the island is open: 0 closed, 1 open. The colour is as strong as that.</summary>
    internal double Grown
    {
        get => _brush.Opacity;
        set
        {
            var grown = Math.Clamp(value, 0, 1);
            if (_brush.Opacity != grown)
                _brush.Opacity = grown;
        }
    }

    internal void SetTint(Color? tint, bool animate)
    {
        var from = _bottom.Color;
        var to = tint is not { } color ? Nothing : _glass ? Color.FromArgb(GlassAlpha, color.R, color.G, color.B) : color;
        var fade = ++_fade; // an older fade no longer reports its end
        Tint = tint;
        IsFading = animate && from != to;
        _bottom.Color = IsFading ? from : to; // under the animation, until its first frame
        if (!IsFading)
        {
            _bottom.BeginAnimation(GradientStop.ColorProperty, null);
            return;
        }

        var animation = new ColorAnimation(from, to, FadeTime);
        animation.Completed += (_, _) =>
        {
            if (fade != _fade)
                return;
            IsFading = false;
            _bottom.Color = to;
            _bottom.BeginAnimation(GradientStop.ColorProperty, null);
            Faded?.Invoke(this, EventArgs.Empty);
        };
        _bottom.BeginAnimation(GradientStop.ColorProperty, animation);
    }

    protected override void OnRender(DrawingContext drawingContext) => drawingContext.DrawRectangle(_brush, null, new Rect(RenderSize));

    protected override void OnRenderSizeChanged(SizeChangedInfo sizeInfo)
    {
        base.OnRenderSizeChanged(sizeInfo);
        if (ActualHeight > 0)
            _strip.Offset = Math.Min(1, IslandLayout.IdleHeight / ActualHeight);
    }
}
