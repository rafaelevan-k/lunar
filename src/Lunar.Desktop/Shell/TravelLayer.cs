using System.Windows;
using System.Windows.Media;

namespace Lunar.Desktop.Shell;

/// <summary>
/// Draws the one copy of an element that travels between the closed island and its page (ADR-0035 §9), while both originals are hidden. Like
/// <see cref="IslandFrame"/> it draws into one visual, so a frame costs no layout. It takes no input. UI thread only.
/// </summary>
internal sealed class TravelLayer : FrameworkElement
{
    private readonly DrawingVisual _drawing = new();
    private TravelEnd? _pill;
    private TravelEnd? _page;
    private Brush? _picture;

    public TravelLayer()
    {
        IsHitTestVisible = false;
        AddVisualChild(_drawing);
    }

    protected override int VisualChildrenCount => 1;

    protected override Visual GetVisualChild(int index) => _drawing;

    internal bool IsTravelling => _pill is not null;

    /// <summary>Where the copy was drawn last, for tests.</summary>
    internal Rect Place { get; private set; } = Rect.Empty;

    /// <summary>Hides both originals. <see cref="Draw"/> must follow before the next frame.</summary>
    internal void Begin(TravelEnd pill, TravelEnd page)
    {
        End();
        _pill = pill;
        _page = page;
        pill.Element.Opacity = 0;
        page.Element.Opacity = 0;
        if (page.Picture is { } picture)
        {
            var brush = new ImageBrush(picture) { Stretch = Stretch.UniformToFill };
            if (brush.CanFreeze)
                brush.Freeze();
            _picture = brush;
        }
    }

    /// <param name="from">The element's place in the closed island.</param>
    /// <param name="to">Its place on the page as the page is drawn now.</param>
    /// <param name="grown">0 at the closed island, 1 at the page.</param>
    /// <param name="pageScale">How large the page is drawn now.</param>
    internal void Draw(Rect from, Rect to, double grown, double pageScale)
    {
        if (_pill is null || _page is null)
            return;
        var part = Math.Clamp(grown, 0, 1);
        var place = new Rect(Between(from.X, to.X, part), Between(from.Y, to.Y, part), Between(from.Width, to.Width, part), Between(from.Height, to.Height, part));
        Place = place;
        using var context = _drawing.RenderOpen();
        if (_picture is not null)
        {
            var radius = Between(_pill.Radius, _page.Radius * pageScale, part);
            context.DrawRoundedRectangle(_picture, null, place, radius, radius);
            return;
        }

        if (_pill.Text is not { } small || _page.Text is not { } large || VisualTreeHelper.GetDrawing(large) is not { } drawing)
            return;
        // The page's own glyphs, read again in every frame: a second that passes on the way is right, and the digits stay sharp at every size.
        var scale = Between(small.FontSize / large.FontSize, pageScale, part);
        var ink = drawing.Bounds;
        context.PushTransform(new MatrixTransform(scale, 0, 0, scale,
            place.X + (place.Width / 2) - (scale * (ink.X + (ink.Width / 2))),
            place.Y + (place.Height / 2) - (scale * large.ActualHeight / 2)));
        DrawGlyphs(context, drawing, Between(small.Foreground, large.Foreground, part));
        context.Pop();
    }

    /// <summary>Takes the copy away and shows the originals again.</summary>
    internal void End()
    {
        if (_pill is null)
            return;
        _pill.Element.ClearValue(OpacityProperty);
        _page?.Element.ClearValue(OpacityProperty);
        _pill = _page = null;
        _picture = null;
        Place = Rect.Empty;
        using var context = _drawing.RenderOpen();
    }

    private static void DrawGlyphs(DrawingContext context, DrawingGroup group, Brush brush)
    {
        foreach (var child in group.Children)
        {
            if (child is GlyphRunDrawing run)
                context.DrawGlyphRun(brush, run.GlyphRun);
            else if (child is DrawingGroup inner)
                DrawGlyphs(context, inner, brush);
        }
    }

    private static double Between(double from, double to, double part) => from + ((to - from) * part);

    private static Brush Between(Brush from, Brush to, double part)
    {
        if (from is not SolidColorBrush { Color: var a } || to is not SolidColorBrush { Color: var b } || a == b)
            return to;
        byte Mix(byte x, byte y) => (byte)Math.Round(Between(x, y, part));
        var brush = new SolidColorBrush(Color.FromArgb(Mix(a.A, b.A), Mix(a.R, b.R), Mix(a.G, b.G), Mix(a.B, b.B)));
        brush.Freeze();
        return brush;
    }
}
