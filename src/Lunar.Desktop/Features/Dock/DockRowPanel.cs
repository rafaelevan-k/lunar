using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace Lunar.Desktop.Features.Dock;

/// <summary>
/// The row of icons (FE-75): they grow softly near the pointer and push the others aside, slide to a new place and come in when they are new. The place of
/// an icon is kept from the middle of the row, which never moves, so the row does not run away from the pointer. It draws a frame only while something
/// moves; with reduced motion everything is at its end at once.
/// </summary>
internal sealed class DockRowPanel : Panel
{
    /// <summary>What grows inside a place; the mark of an open app does not.</summary>
    public static readonly DependencyProperty GrowsProperty = DependencyProperty.RegisterAttached("Grows", typeof(bool), typeof(DockRowPanel), new PropertyMetadata(false));

    public const double Slot = DockLayout.IconSize + DockLayout.IconGap;

    /// <summary>How much an icon right below the pointer grows, and how far from it the last one that grows is.</summary>
    internal const double Grow = 0.4;
    internal const double Reach = 2.6 * Slot;

    private const double GrowRate = 16; // the part of the way left shrinks by e in 1/rate seconds
    private const double SlideRate = 14;
    private const double Done = 0.002;

    private readonly Dictionary<UIElement, Place> _places = [];
    private TimeSpan? _last;
    private double _width = double.NaN;
    private double _pointer;
    private bool _near;
    private double _strength;
    private UIElement? _held;
    private double _heldAt;
    private bool _moving;

    public DockRowPanel() => Unloaded += (_, _) => StopFrames();

    public static bool GetGrows(DependencyObject element)
    {
        ArgumentNullException.ThrowIfNull(element);
        return (bool)element.GetValue(GrowsProperty);
    }

    public static void SetGrows(DependencyObject element, bool value)
    {
        ArgumentNullException.ThrowIfNull(element);
        element.SetValue(GrowsProperty, value);
    }

    /// <summary>Icons grow under the pointer.</summary>
    public bool Magnifies { get; set; }

    /// <summary>Nothing slides or grows step by step.</summary>
    public bool IsStill { get; set; }

    /// <summary>Frames are drawn now.</summary>
    internal bool IsMoving => _moving;

    /// <summary>How wide the row is when nothing has grown.</summary>
    internal double PlainWidth => InternalChildren.Count * Slot;

    /// <param name="fromMiddle">Where the pointer is, from the middle of the row; null when it has left.</param>
    public void Point(double? fromMiddle)
    {
        _near = fromMiddle is not null;
        _pointer = fromMiddle ?? _pointer;
        if (Magnifies && !IsStill || _strength > 0)
            Move();
    }

    /// <summary>The user drags this child: it stays under the pointer. Null when it was let go.</summary>
    public void Hold(UIElement? child, double fromMiddle = 0)
    {
        if (_held is not null && _held != child && _places.TryGetValue(_held, out var left))
            left.At = _heldAt; // it slides from where it was let go
        _held = child;
        _heldAt = fromMiddle;
        if (_held is not null)
            SetZIndex(_held, 1);
        foreach (var other in _places.Keys.Where(other => other != _held))
            SetZIndex(other, 0);
        Move();
    }

    protected override Size MeasureOverride(Size availableSize)
    {
        foreach (UIElement child in InternalChildren)
            child.Measure(new Size(Slot, DockLayout.IconSize));
        Settle();
        return new Size(_width + Extra(), DockLayout.IconSize);
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        var children = InternalChildren.Cast<UIElement>().ToList();
        var extras = children.Select(child => DockLayout.IconSize * (ScaleOf(child) - 1)).ToList();
        for (var i = 0; i < children.Count; i++)
        {
            var child = children[i];
            var middle = MiddleOf(child);
            // What grew to the left of it pushes it to the right, and the other way round.
            var pushed = child == _held ? 0 : children.Select((other, j) => j == i || other == _held ? 0 : MiddleOf(other) < middle ? extras[j] : -extras[j]).Sum() / 2;
            var wide = Slot + Math.Max(0, extras[i]);
            child.Arrange(new Rect((finalSize.Width / 2) + middle + pushed - (wide / 2), 0, wide, DockLayout.IconSize));
            Scale(child, ScaleOf(child));
        }

        return finalSize;
    }

    protected override void OnVisualChildrenChanged(DependencyObject visualAdded, DependencyObject visualRemoved)
    {
        base.OnVisualChildrenChanged(visualAdded, visualRemoved);
        // An icon that only changes its place is taken out and put back; those that stay away are forgotten with the next layout.
        Move();
    }

    private double MiddleOf(UIElement child) => child == _held ? _heldAt : _places[child].At;

    private double ScaleOf(UIElement child)
    {
        var place = _places[child];
        var near = child == _held ? 0 : Math.Abs(_pointer - place.At) / Reach;
        var grown = Magnifies && !IsStill && near < 1 ? Grow * _strength * (0.5 + (0.5 * Math.Cos(Math.PI * near))) : 0;
        return (1 + grown) * place.Here;
    }

    private double Extra() => InternalChildren.Cast<UIElement>().Sum(child => DockLayout.IconSize * Math.Max(0, ScaleOf(child) - 1));

    // Every child has a place; where it should be follows from its index.
    private void Settle()
    {
        var count = InternalChildren.Count;
        foreach (var gone in _places.Keys.Where(child => !InternalChildren.Contains(child)).ToList())
            _places.Remove(gone);
        var first = _places.Count == 0;
        for (var i = 0; i < count; i++)
        {
            var goal = ((i + 0.5) * Slot) - (count * Slot / 2);
            if (!_places.TryGetValue(InternalChildren[i], out var place))
                _places[InternalChildren[i]] = place = new Place { At = goal, Here = first || IsStill ? 1 : 0.3 };
            place.Goal = goal;
            if (IsStill || first)
                (place.At, place.Here) = (goal, 1);
        }

        if (IsStill || first || double.IsNaN(_width))
            _width = count * Slot;
    }

    private void Move()
    {
        InvalidateMeasure();
        InvalidateArrange();
        if (_moving || IsStill)
            return;
        _moving = true;
        _last = null;
        CompositionTarget.Rendering += OnFrame;
    }

    private void StopFrames()
    {
        if (!_moving)
            return;
        _moving = false;
        CompositionTarget.Rendering -= OnFrame;
    }

    private void OnFrame(object? sender, EventArgs e)
    {
        var now = ((RenderingEventArgs)e).RenderingTime;
        if (now == _last)
            return;
        var seconds = _last is { } last ? Math.Min(0.05, (now - last).TotalSeconds) : 0;
        _last = now;
        if (seconds == 0)
            return;

        var goal = _near && Magnifies && !IsStill ? 1d : 0;
        var moves = Step(ref _strength, goal, seconds, GrowRate, Done);
        moves |= Step(ref _width, InternalChildren.Count * Slot, seconds, SlideRate, 0.1);
        foreach (var place in _places.Values)
        {
            var (at, here) = (place.At, place.Here);
            moves |= Step(ref at, place.Goal, seconds, SlideRate, 0.1) | Step(ref here, 1, seconds, GrowRate, Done);
            (place.At, place.Here) = (at, here);
        }

        InvalidateMeasure();
        InvalidateArrange();
        if (!moves)
            StopFrames();
    }

    private static bool Step(ref double value, double goal, double seconds, double rate, double done)
    {
        if (value == goal)
            return false;
        value += (goal - value) * (1 - Math.Exp(-seconds * rate));
        if (Math.Abs(goal - value) < done)
            value = goal;
        return true;
    }

    private void Scale(UIElement child, double scale)
    {
        var place = _places[child];
        place.Part ??= Find(child);
        if (place.Part is not { } part)
            return;
        if (part.RenderTransform is not ScaleTransform { IsFrozen: false } transform)
        {
            part.RenderTransformOrigin = new Point(0.5, 1); // it grows up, out of the glass
            part.RenderTransform = transform = new ScaleTransform();
        }

        if (transform.ScaleX != scale)
            transform.ScaleX = transform.ScaleY = scale;
    }

    private static UIElement? Find(DependencyObject root)
    {
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
        {
            var child = VisualTreeHelper.GetChild(root, i);
            if (child is UIElement part && GetGrows(part))
                return part;
            if (Find(child) is { } inner)
                return inner;
        }

        return null;
    }

    private sealed class Place
    {
        public double At;
        public double Goal;
        public double Here; // 1 once it has come in
        public UIElement? Part;
    }
}
