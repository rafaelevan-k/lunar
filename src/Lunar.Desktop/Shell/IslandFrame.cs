using System.Windows;
using System.Windows.Media;

namespace Lunar.Desktop.Shell;

/// <summary>
/// The black shape and its thin line while the island moves (ADR-0035). It is drawn into one visual, so a frame costs no layout, and it may reach
/// a little past the panel when the spring does. At rest it is empty and the pill's own border is seen.
/// </summary>
internal sealed class IslandFrame : FrameworkElement
{
    private readonly DrawingVisual _drawing = new();

    public IslandFrame() => AddVisualChild(_drawing);

    protected override int VisualChildrenCount => 1;

    protected override Visual GetVisualChild(int index) => _drawing;

    internal void Draw(Geometry? shape, Brush? fill, Geometry? line, Brush? stroke, double thickness)
    {
        using var context = _drawing.RenderOpen();
        if (shape is not null)
            context.DrawGeometry(fill, null, shape);
        if (line is null || stroke is null || thickness <= 0)
            return;
        var pen = new Pen(stroke, thickness);
        if (pen.CanFreeze)
            pen.Freeze();
        context.DrawGeometry(null, pen, line);
    }

    internal void Clear()
    {
        using var context = _drawing.RenderOpen();
    }
}
