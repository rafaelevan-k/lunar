using System.Windows;
using System.Windows.Media;

namespace Lunar.Desktop.Controls;

/// <summary>A thin ring that empties clockwise from the top (ADR-0037): what is left of a focus session. Drawn, without any animation of its own.</summary>
public sealed class ProgressRing : FrameworkElement
{
    /// <summary>The part that has passed, 0 to 1. The ring shows the rest.</summary>
    public static readonly DependencyProperty ElapsedPartProperty = DependencyProperty.Register(
        nameof(ElapsedPart), typeof(double), typeof(ProgressRing), new FrameworkPropertyMetadata(0d, FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty RingBrushProperty = DependencyProperty.Register(
        nameof(RingBrush), typeof(Brush), typeof(ProgressRing), new FrameworkPropertyMetadata(Brushes.White, FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty TrackBrushProperty = DependencyProperty.Register(
        nameof(TrackBrush), typeof(Brush), typeof(ProgressRing), new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));

    private const double Thickness = 3;

    public double ElapsedPart
    {
        get => (double)GetValue(ElapsedPartProperty);
        set => SetValue(ElapsedPartProperty, value);
    }

    public Brush? RingBrush
    {
        get => (Brush?)GetValue(RingBrushProperty);
        set => SetValue(RingBrushProperty, value);
    }

    public Brush? TrackBrush
    {
        get => (Brush?)GetValue(TrackBrushProperty);
        set => SetValue(TrackBrushProperty, value);
    }

    protected override void OnRender(DrawingContext drawingContext)
    {
        var radius = (Math.Min(ActualWidth, ActualHeight) - Thickness) / 2;
        if (radius <= 0)
            return;
        var middle = new Point(ActualWidth / 2, ActualHeight / 2);
        if (TrackBrush is { } track)
            drawingContext.DrawEllipse(null, new Pen(track, Thickness), middle, radius, radius);
        var passed = double.IsFinite(ElapsedPart) ? Math.Clamp(ElapsedPart, 0, 1) : 0;
        if (passed >= 0.999)
            return;
        var pen = new Pen(RingBrush, Thickness) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round };
        if (passed <= 0.001)
        {
            drawingContext.DrawEllipse(null, pen, middle, radius, radius);
            return;
        }

        var angle = passed * 2 * Math.PI;
        var arc = new StreamGeometry();
        using (var context = arc.Open())
        {
            context.BeginFigure(new Point(middle.X + (radius * Math.Sin(angle)), middle.Y - (radius * Math.Cos(angle))), false, false);
            context.ArcTo(new Point(middle.X, middle.Y - radius), new Size(radius, radius), 0, passed < 0.5, SweepDirection.Clockwise, true, false);
        }

        arc.Freeze();
        drawingContext.DrawGeometry(null, pen, arc);
    }
}
