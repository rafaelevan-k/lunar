using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using Lunar.Desktop.Behaviors;

namespace Lunar.Desktop.Controls;

/// <summary>
/// The one face of every control in Lunar's ordinary windows (FE-66, ADR-0048): a soft fill without a line at rest, a thin line under the pointer, a
/// darker fill while pressed, the accent when it is on or chosen, and a clear ring with a gap for the keyboard. A switch is the same face with a knob.
/// The templates in Themes/SoftControls.xaml only say what the face belongs to; how a state looks is decided here and nowhere else.
/// </summary>
/// <remarks>
/// A state fades in and out in a moment (FE-68), a press the quickest; the click itself never waits for it. With reduced motion, and while the face is not
/// on screen, it changes at once. High Contrast has no soft fills, so <see cref="AlwaysLined"/> keeps the line there.
/// </remarks>
public sealed class SoftFace : Decorator
{
    private const double RingGap = 2;
    private const double RingWidth = 2;
    private const double KnobInset = 3;

    private static readonly TimeSpan Quick = TimeSpan.FromMilliseconds(80);
    private static readonly TimeSpan Soft = TimeSpan.FromMilliseconds(160);
    private static readonly TimeSpan Switching = TimeSpan.FromMilliseconds(200);
    private static readonly IEasingFunction Ease = Frozen();

    // Before the states, which refer to them.
    private static readonly DependencyProperty HeatProperty = Amount("Heat");
    private static readonly DependencyProperty DepthProperty = Amount("Depth");
    private static readonly DependencyProperty OnAmountProperty = Amount("OnAmount");

    public static readonly DependencyProperty FillProperty = Brush(nameof(Fill));
    public static readonly DependencyProperty HotFillProperty = Brush(nameof(HotFill));
    public static readonly DependencyProperty PressedFillProperty = Brush(nameof(PressedFill));
    public static readonly DependencyProperty OnFillProperty = Brush(nameof(OnFill));
    public static readonly DependencyProperty LineProperty = Brush(nameof(Line));
    public static readonly DependencyProperty RingProperty = Brush(nameof(Ring));
    public static readonly DependencyProperty KnobProperty = Brush(nameof(Knob));
    public static readonly DependencyProperty OnKnobProperty = Brush(nameof(OnKnob));

    public static readonly DependencyProperty RadiusProperty = DependencyProperty.Register(
        nameof(Radius), typeof(double), typeof(SoftFace), new FrameworkPropertyMetadata(10.0, FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty AlwaysLinedProperty = DependencyProperty.Register(
        nameof(AlwaysLined), typeof(bool), typeof(SoftFace), new FrameworkPropertyMetadata(false, FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty IsHotProperty = State(nameof(IsHot), (face, on) => face.Move(HeatProperty, on));
    public static readonly DependencyProperty IsPressedProperty = State(nameof(IsPressed), (face, on) => face.Move(DepthProperty, on));
    public static readonly DependencyProperty IsOnProperty = State(nameof(IsOn), (face, on) => face.Move(OnAmountProperty, on));
    public static readonly DependencyProperty HasFocusProperty = State(nameof(HasFocus), (face, on) => face.UpdateRing(on));

    public static readonly DependencyProperty RingsForMouseProperty = DependencyProperty.Register(
        nameof(RingsForMouse), typeof(bool), typeof(SoftFace), new PropertyMetadata(false));

    private bool _ringed;

    public Brush? Fill
    {
        get => (Brush?)GetValue(FillProperty);
        set => SetValue(FillProperty, value);
    }

    public Brush? HotFill
    {
        get => (Brush?)GetValue(HotFillProperty);
        set => SetValue(HotFillProperty, value);
    }

    public Brush? PressedFill
    {
        get => (Brush?)GetValue(PressedFillProperty);
        set => SetValue(PressedFillProperty, value);
    }

    public Brush? OnFill
    {
        get => (Brush?)GetValue(OnFillProperty);
        set => SetValue(OnFillProperty, value);
    }

    public Brush? Line
    {
        get => (Brush?)GetValue(LineProperty);
        set => SetValue(LineProperty, value);
    }

    public Brush? Ring
    {
        get => (Brush?)GetValue(RingProperty);
        set => SetValue(RingProperty, value);
    }

    /// <summary>Set for a switch: the knob while it is off.</summary>
    public Brush? Knob
    {
        get => (Brush?)GetValue(KnobProperty);
        set => SetValue(KnobProperty, value);
    }

    public Brush? OnKnob
    {
        get => (Brush?)GetValue(OnKnobProperty);
        set => SetValue(OnKnobProperty, value);
    }

    /// <summary>Of the corners; never more than half the height.</summary>
    public double Radius
    {
        get => (double)GetValue(RadiusProperty);
        set => SetValue(RadiusProperty, value);
    }

    /// <summary>The line is there at rest too, for High Contrast.</summary>
    public bool AlwaysLined
    {
        get => (bool)GetValue(AlwaysLinedProperty);
        set => SetValue(AlwaysLinedProperty, value);
    }

    public bool IsHot
    {
        get => (bool)GetValue(IsHotProperty);
        set => SetValue(IsHotProperty, value);
    }

    public bool IsPressed
    {
        get => (bool)GetValue(IsPressedProperty);
        set => SetValue(IsPressedProperty, value);
    }

    public bool IsOn
    {
        get => (bool)GetValue(IsOnProperty);
        set => SetValue(IsOnProperty, value);
    }

    /// <summary>The control has the keyboard. The ring is left out when it got it from a click, unless <see cref="RingsForMouse"/>.</summary>
    public bool HasFocus
    {
        get => (bool)GetValue(HasFocusProperty);
        set => SetValue(HasFocusProperty, value);
    }

    /// <summary>For fields, where a click also begins typing.</summary>
    public bool RingsForMouse
    {
        get => (bool)GetValue(RingsForMouseProperty);
        set => SetValue(RingsForMouseProperty, value);
    }

    /// <summary>The ring is drawn. For tests.</summary>
    internal bool IsRinged => _ringed;

    /// <summary>How far the switch or choice is drawn as on, 0 to 1. For tests.</summary>
    internal double OnAmount => (double)GetValue(OnAmountProperty);

    internal double Heat => (double)GetValue(HeatProperty);

    protected override void OnRender(DrawingContext drawingContext)
    {
        ArgumentNullException.ThrowIfNull(drawingContext);
        var area = new Rect(RenderSize);
        if (area.Width <= 0 || area.Height <= 0)
            return;

        var radius = Math.Min(Radius, Math.Min(area.Width, area.Height) / 2);
        var on = OnAmount;
        Layer(Fill, 1);
        Layer(HotFill, Heat * (1 - on));
        Layer(PressedFill, (double)GetValue(DepthProperty) * (1 - on));
        Layer(OnFill, on);

        var line = AlwaysLined ? 1 : Heat;
        if (line > 0 && Line is { } lineBrush)
        {
            // A whole number of device pixels, so the line is even all the way round.
            var scale = VisualTreeHelper.GetDpi(this).DpiScaleX;
            var width = Math.Max(1, Math.Round(scale)) / scale;
            drawingContext.PushOpacity(line);
            drawingContext.DrawRoundedRectangle(null, Pen(lineBrush, width), Rect.Inflate(area, -width / 2, -width / 2), radius - (width / 2), radius - (width / 2));
            drawingContext.Pop();
        }

        if (Knob is { } knob)
        {
            var size = (area.Height / 2) - KnobInset;
            var centre = new Point(area.Left + KnobInset + size + ((area.Width - (2 * (KnobInset + size))) * on), area.Top + (area.Height / 2));
            drawingContext.DrawEllipse(knob, null, centre, size, size);
            if (on > 0 && OnKnob is { } onKnob)
            {
                drawingContext.PushOpacity(on);
                drawingContext.DrawEllipse(onKnob, null, centre, size, size);
                drawingContext.Pop();
            }
        }

        if (_ringed && Ring is { } ring)
        {
            const double Out = RingGap + (RingWidth / 2);
            drawingContext.DrawRoundedRectangle(null, Pen(ring, RingWidth), Rect.Inflate(area, Out, Out), radius + Out, radius + Out);
        }

        void Layer(Brush? brush, double amount)
        {
            if (brush is null || amount <= 0)
                return;
            if (amount < 1)
                drawingContext.PushOpacity(amount);
            drawingContext.DrawRoundedRectangle(brush, null, area, radius, radius);
            if (amount < 1)
                drawingContext.Pop();
        }
    }

    private static Pen Pen(Brush brush, double width)
    {
        var pen = new Pen(brush, width);
        if (pen.CanFreeze)
            pen.Freeze();
        return pen;
    }

    private void Move(DependencyProperty amount, bool on)
    {
        var to = on ? 1.0 : 0.0;
        var from = (double)GetValue(amount);
        SetValue(amount, to);
        var duration = amount == OnAmountProperty ? Switching : on ? Quick : Soft;
        BeginAnimation(amount, IsLoaded && IsVisible && !Motion.GetReduceMotion(this)
            ? new DoubleAnimation(from, to, duration) { EasingFunction = Ease, FillBehavior = FillBehavior.Stop }
            : null);
    }

    private static CubicEase Frozen()
    {
        var ease = new CubicEase { EasingMode = EasingMode.EaseOut };
        ease.Freeze();
        return ease;
    }

    private void UpdateRing(bool focused)
    {
        _ringed = focused && (RingsForMouse || InputManager.Current.MostRecentInputDevice is not (MouseDevice or StylusDevice or TouchDevice));
        InvalidateVisual();
    }

    private static DependencyProperty Brush(string name) => DependencyProperty.Register(
        name, typeof(Brush), typeof(SoftFace), new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));

    private static DependencyProperty Amount(string name) => DependencyProperty.Register(
        name, typeof(double), typeof(SoftFace), new FrameworkPropertyMetadata(0.0, FrameworkPropertyMetadataOptions.AffectsRender));

    private static DependencyProperty State(string name, Action<SoftFace, bool> changed) => DependencyProperty.Register(
        name, typeof(bool), typeof(SoftFace), new PropertyMetadata(false, (d, e) => changed((SoftFace)d, (bool)e.NewValue)));
}
