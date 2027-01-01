using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Media.Animation;
using Lunar.Desktop.Behaviors;

namespace Lunar.Desktop.Controls;

/// <summary>
/// The mark behind the chosen item of a list, which glides from the old item to the new one (FE-68). It stands in the template of the list, below the
/// items. The choice itself has already happened: nothing waits for the mark. With reduced motion, on first sight, and when only the size of the list
/// changes, it is in its place at once. A list whose items are made again after every change (the choices in Settings) keeps its mark.
/// </summary>
public sealed class SelectionGlide : FrameworkElement
{
    internal static readonly TimeSpan Duration = TimeSpan.FromMilliseconds(200);

    public static readonly DependencyProperty FillProperty = DependencyProperty.Register(
        nameof(Fill), typeof(Brush), typeof(SelectionGlide), new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty RadiusProperty = DependencyProperty.Register(
        nameof(Radius), typeof(double), typeof(SelectionGlide), new FrameworkPropertyMetadata(10.0, FrameworkPropertyMetadataOptions.AffectsRender));

    private static readonly DependencyProperty MarkProperty = DependencyProperty.Register(
        "Mark", typeof(Rect), typeof(SelectionGlide), new FrameworkPropertyMetadata(Rect.Empty, FrameworkPropertyMetadataOptions.AffectsRender));

    private static readonly IEasingFunction Ease = Frozen(new CubicEase { EasingMode = EasingMode.EaseOut });

    private int _index = -1;
    private Rect _target = Rect.Empty;

    public SelectionGlide()
    {
        IsHitTestVisible = false;
        Loaded += (_, _) =>
        {
            LayoutUpdated += OnLayoutUpdated;
            OnLayoutUpdated(null, EventArgs.Empty); // the list was laid out before it was loaded
        };
        Unloaded += (_, _) => LayoutUpdated -= OnLayoutUpdated;
    }

    public Brush? Fill
    {
        get => (Brush?)GetValue(FillProperty);
        set => SetValue(FillProperty, value);
    }

    public double Radius
    {
        get => (double)GetValue(RadiusProperty);
        set => SetValue(RadiusProperty, value);
    }

    /// <summary>Where the mark is drawn now. For tests.</summary>
    internal Rect Mark => (Rect)GetValue(MarkProperty);

    /// <summary>Where it goes. For tests.</summary>
    internal Rect Target => _target;

    internal bool IsGliding => Mark != _target;

    protected override void OnRender(DrawingContext drawingContext)
    {
        ArgumentNullException.ThrowIfNull(drawingContext);
        if (Mark is { IsEmpty: false, Width: > 0, Height: > 0 } mark)
            drawingContext.DrawRoundedRectangle(Fill, null, mark, Math.Min(Radius, mark.Height / 2), Math.Min(Radius, mark.Height / 2));
    }

    // Cheap when nothing moved: one look-up and one comparison, and only while the list is on screen.
    private void OnLayoutUpdated(object? sender, EventArgs e)
    {
        if (!IsVisible)
        {
            _index = -1; // next time it is simply there
            return;
        }

        var (index, item) = Chosen();
        var target = item is { ActualWidth: > 0 } && IsAncestorOfBoth(item) ? item.TransformToVisual(this).TransformBounds(new Rect(item.RenderSize)) : Rect.Empty;
        if (index == _index && target == _target)
            return;
        if (target.IsEmpty && item is not null)
            return; // made again, not laid out yet
        var glides = index != _index && _index >= 0 && !_target.IsEmpty && !target.IsEmpty && !Motion.GetReduceMotion(this);
        var from = Mark;
        (_index, _target) = (index, target);
        SetValue(MarkProperty, target);
        BeginAnimation(MarkProperty, glides ? new RectAnimation(from, target, Duration) { EasingFunction = Ease, FillBehavior = FillBehavior.Stop } : null);
    }

    private bool IsAncestorOfBoth(FrameworkElement item) => TemplatedParent is Visual list && list.IsAncestorOf(item) && list.IsAncestorOf(this);

    private (int Index, FrameworkElement? Item) Chosen()
    {
        if (TemplatedParent is not ItemsControl list)
            return (-1, null);
        if (list is Selector selector)
            return (selector.SelectedIndex, list.ItemContainerGenerator.ContainerFromIndex(selector.SelectedIndex) is FrameworkElement container ? FaceOf(container) : null);
        for (var i = 0; i < list.Items.Count; i++)
        {
            if (list.ItemContainerGenerator.ContainerFromIndex(i) is FrameworkElement made && Find<ChoiceButton>(made) is { IsChosen: true } choice)
                return (i, choice);
        }

        return (-1, null);
    }

    // The face inside the container, which has a margin of its own.
    private static FrameworkElement FaceOf(FrameworkElement container) => (FrameworkElement?)Find<SoftFace>(container) ?? container;

    private static T? Find<T>(DependencyObject root)
        where T : DependencyObject
    {
        if (root is T found)
            return found;
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
        {
            if (Find<T>(VisualTreeHelper.GetChild(root, i)) is { } inner)
                return inner;
        }

        return null;
    }

    private static T Frozen<T>(T easing)
        where T : Freezable
    {
        easing.Freeze();
        return easing;
    }
}
