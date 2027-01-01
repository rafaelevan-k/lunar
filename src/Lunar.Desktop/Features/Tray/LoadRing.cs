using System.Windows;
using System.Windows.Automation.Peers;
using System.Windows.Media;
using System.Windows.Media.Animation;

namespace Lunar.Desktop.Features.Tray;

/// <summary>
/// A ring that fills clockwise from the top with a percentage (FE-73). It goes to a new value softly in a few pictures, or at once with
/// <see cref="IsStill"/>. Without a value only its track is there.
/// </summary>
internal sealed class LoadRing : FrameworkElement
{
    public static readonly DependencyProperty PercentProperty = DependencyProperty.Register(nameof(Percent), typeof(double?), typeof(LoadRing),
        new FrameworkPropertyMetadata(null, (d, e) => ((LoadRing)d).Go((double?)e.OldValue, (double?)e.NewValue)));

    public static readonly DependencyProperty IsStillProperty = DependencyProperty.Register(nameof(IsStill), typeof(bool), typeof(LoadRing), new FrameworkPropertyMetadata(false));

    public static readonly DependencyProperty RingBrushProperty = DependencyProperty.Register(nameof(RingBrush), typeof(Brush), typeof(LoadRing),
        new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));

    private static readonly DependencyProperty ShownProperty = DependencyProperty.Register(nameof(Shown), typeof(double), typeof(LoadRing),
        new FrameworkPropertyMetadata(0d, FrameworkPropertyMetadataOptions.AffectsRender));

    private const double Thickness = 3;
    private const double TrackOpacity = 0.28;
    private static readonly Duration Travel = TimeSpan.FromMilliseconds(400);

    /// <summary>0 to 100, or null when there is no value.</summary>
    public double? Percent { get => (double?)GetValue(PercentProperty); set => SetValue(PercentProperty, value); }

    /// <summary>A new value is there at once.</summary>
    public bool IsStill { get => (bool)GetValue(IsStillProperty); set => SetValue(IsStillProperty, value); }

    public Brush? RingBrush { get => (Brush?)GetValue(RingBrushProperty); set => SetValue(RingBrushProperty, value); }

    /// <summary>What is drawn at this moment.</summary>
    internal double Shown => (double)GetValue(ShownProperty);

    private void Go(double? from, double? to)
    {
        var target = Math.Clamp(to ?? 0, 0, 100);
        if (IsStill || from is null || to is null || !IsVisible || Math.Abs(Shown - target) < 0.5)
        {
            BeginAnimation(ShownProperty, null);
            SetValue(ShownProperty, target);
            return;
        }

        // Every picture of a see-through window costs, so a few are enough for so small a movement.
        var move = new DoubleAnimation(target, Travel) { EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut } };
        Timeline.SetDesiredFrameRate(move, 30);
        BeginAnimation(ShownProperty, move);
    }

    protected override void OnRender(DrawingContext drawingContext)
    {
        var radius = (Math.Min(ActualWidth, ActualHeight) - Thickness) / 2;
        if (radius <= 0 || RingBrush is not { } brush)
            return;
        var middle = new Point(ActualWidth / 2, ActualHeight / 2);
        drawingContext.PushOpacity(TrackOpacity);
        drawingContext.DrawEllipse(null, new Pen(brush, Thickness), middle, radius, radius);
        drawingContext.Pop();
        if (Percent is null || Shown < 0.5)
            return;
        var pen = new Pen(brush, Thickness) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round };
        if (Shown > 99.5)
        {
            drawingContext.DrawEllipse(null, pen, middle, radius, radius);
            return;
        }

        var angle = Shown / 50 * Math.PI;
        var arc = new StreamGeometry();
        using (var context = arc.Open())
        {
            context.BeginFigure(new Point(middle.X, middle.Y - radius), false, false);
            context.ArcTo(new Point(middle.X + (radius * Math.Sin(angle)), middle.Y - (radius * Math.Cos(angle))), new Size(radius, radius), 0, Shown > 50, SweepDirection.Clockwise, true, false);
        }

        arc.Freeze();
        drawingContext.DrawGeometry(null, pen, arc);
    }

    // So that a screen reader finds it, by its name with the number in it.
    protected override AutomationPeer OnCreateAutomationPeer() => new Peer(this);

    private sealed class Peer(LoadRing owner) : FrameworkElementAutomationPeer(owner)
    {
        protected override AutomationControlType GetAutomationControlTypeCore() => AutomationControlType.Text;

        protected override string GetClassNameCore() => nameof(LoadRing);
    }
}
