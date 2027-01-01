using System.Windows;
using System.Windows.Media;
using Lunar.Desktop.Glass;

namespace Lunar.Desktop.Shell;

/// <summary>
/// The glass of the island (FE-78, ADR-0049), below everything else in its window. It is as large as the window and only the numbers of its shader follow
/// the outline, so a frame of a movement costs no layout. The Notch is the same pane with its upper part beyond the edge of the screen.
/// </summary>
internal sealed class IslandGlass : FrameworkElement
{
    private readonly GlassEffect _effect = new();
    private Rect? _region;
    private ImageSource? _picture;
    private Rect _outline;
    private double _radius;
    private bool _notch;

    public IslandGlass()
    {
        IsHitTestVisible = false;
        Visibility = Visibility.Collapsed;
        Effect = _effect;
    }

    /// <summary>There is a picture of what is behind, so glass can be drawn.</summary>
    internal bool HasPicture => _picture is not null;

    /// <summary>The numbers of the shader; for tests.</summary>
    internal GlassEffect Numbers => _effect;

    /// <summary>Takes the picture of <paramref name="behind"/>, or nothing.</summary>
    internal void Take(GlassBackdrop? behind)
    {
        _region = behind?.Region;
        Show(behind?.Picture);
    }

    /// <summary>A picture that stays as it is, for the picture of the island in Settings.</summary>
    /// <param name="region">The part of it that is behind, in units of this element.</param>
    internal void Take(ImageSource still, Rect region)
    {
        _region = region;
        Show(still);
    }

    private void Show(ImageSource? picture)
    {
        if (picture is null)
        {
            _picture = null;
            return;
        }

        if (_picture != picture)
        {
            _picture = picture;
            _effect.Behind = new ImageBrush(picture) { Stretch = Stretch.Fill };
        }

        Aim();
    }

    internal void Paint(Color ground, int transparency, double pixel) => _effect.Paint(ground, transparency, pixel, GlassLook.Brightest);

    /// <param name="outline">In units of the window.</param>
    /// <param name="radius">Of the corners; of the lower ones of a Notch.</param>
    internal void Place(Rect outline, double radius, bool notch)
    {
        (_outline, _radius, _notch) = (outline, radius, notch);
        Put();
    }

    // The upper corners of a Notch, and the light and the bend of its upper edge, lie above the screen.
    private void Put()
    {
        var above = _notch ? _radius + 24 : 0;
        _effect.Put(ActualWidth, ActualHeight, _outline.X + (_outline.Width / 2), _outline.Y + ((_outline.Height - above) / 2), _outline.Width, _outline.Height + above, _radius);
    }

    private void Aim()
    {
        if (_region is { Width: > 0, Height: > 0 } region && ActualWidth > 0 && ActualHeight > 0)
            _effect.Aim(new Rect(0, 0, ActualWidth, ActualHeight), region);
    }

    protected override void OnRender(DrawingContext drawingContext) => drawingContext.DrawRectangle(Brushes.White, null, new Rect(RenderSize));

    protected override void OnRenderSizeChanged(SizeChangedInfo sizeInfo)
    {
        base.OnRenderSizeChanged(sizeInfo);
        Put();
        Aim();
    }
}
