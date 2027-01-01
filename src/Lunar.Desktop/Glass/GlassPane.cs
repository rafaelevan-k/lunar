using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shapes;

namespace Lunar.Desktop.Glass;

/// <summary>
/// A rounded pane of liquid glass with content on it (ADR-0049). Put the content in as its children. It is solid, in the colours of the palette, while
/// <see cref="IsSolid"/> is set or there is no picture of what is behind yet, so its content can always be read.
/// </summary>
internal sealed class GlassPane : Grid
{
    public static readonly DependencyProperty TransparencyProperty = DependencyProperty.Register(nameof(Transparency), typeof(int), typeof(GlassPane),
        new FrameworkPropertyMetadata(60, (d, _) => ((GlassPane)d).Paint()));

    public static readonly DependencyProperty RadiusProperty = DependencyProperty.Register(nameof(Radius), typeof(double), typeof(GlassPane),
        new FrameworkPropertyMetadata(20d, (d, _) => ((GlassPane)d).Cut()));

    public static readonly DependencyProperty IsSolidProperty = DependencyProperty.Register(nameof(IsSolid), typeof(bool), typeof(GlassPane),
        new FrameworkPropertyMetadata(false, (d, _) => ((GlassPane)d).Paint()));

    public static readonly DependencyProperty HasPlateProperty = DependencyProperty.Register(nameof(HasPlate), typeof(bool), typeof(GlassPane),
        new FrameworkPropertyMetadata(false, (d, _) => ((GlassPane)d).Paint()));

    /// <summary>The colour the glass has, from the palette: the ground that its text and icons are made for.</summary>
    public static readonly DependencyProperty GroundProperty = DependencyProperty.Register(nameof(Ground), typeof(Color), typeof(GlassPane),
        new FrameworkPropertyMetadata(Colors.Black, (d, _) => ((GlassPane)d).Paint()));

    /// <summary>The ground a symbol or a text on bare glass needs to be seen over anything; nothing while the pane is solid. Set by the pane.</summary>
    public static readonly DependencyProperty PlateBrushProperty = DependencyProperty.Register(nameof(PlateBrush), typeof(Brush), typeof(GlassPane),
        new FrameworkPropertyMetadata(Brushes.Transparent));

    private const double PlateInset = 6;

    private readonly GlassEffect _effect = new();
    private readonly Rectangle _glass = new() { Fill = Brushes.White, IsHitTestVisible = false, Visibility = Visibility.Collapsed };
    private readonly Border _plate = new() { IsHitTestVisible = false, Margin = new Thickness(PlateInset), Visibility = Visibility.Collapsed };
    private readonly Border _solid = new() { IsHitTestVisible = false, BorderThickness = new Thickness(1) };
    private GlassBackdrop? _behind;
    private ImageBrush? _brush;
    private bool _dimmed;

    public GlassPane()
    {
        _glass.Effect = _effect;
        _solid.SetResourceReference(Border.BackgroundProperty, "Lunar.Brush.Background");
        _solid.SetResourceReference(Border.BorderBrushProperty, "Lunar.Brush.Border");
        SetResourceReference(GroundProperty, "Lunar.Color.Background");
        Background = Brushes.Transparent; // the whole pane takes the pointer, not only its content
        Children.Add(_solid);
        Children.Add(_glass);
        Children.Add(_plate);
        SizeChanged += (_, _) => Cut();
        LayoutUpdated += (_, _) => Aim();
        Cut();
        Paint();
    }

    /// <summary>0 is solid, 100 is clear.</summary>
    public int Transparency { get => (int)GetValue(TransparencyProperty); set => SetValue(TransparencyProperty, value); }

    public double Radius { get => (double)GetValue(RadiusProperty); set => SetValue(RadiusProperty, value); }

    /// <summary>No glass at all: High Contrast, the transparency effects of Windows are off, or Lunar cannot leave itself out of screen copies.</summary>
    public bool IsSolid { get => (bool)GetValue(IsSolidProperty); set => SetValue(IsSolidProperty, value); }

    /// <summary>There is text on the pane: a plate below it gives what the glass does not.</summary>
    public bool HasPlate { get => (bool)GetValue(HasPlateProperty); set => SetValue(HasPlateProperty, value); }

    /// <summary>Dims what is bright behind the whole pane instead of a plate, as the island does. Only for the dark ground.</summary>
    internal bool IsDimmed
    {
        get => _dimmed;
        set
        {
            _dimmed = value;
            Paint();
        }
    }

    public Color Ground { get => (Color)GetValue(GroundProperty); set => SetValue(GroundProperty, value); }

    public Brush PlateBrush { get => (Brush)GetValue(PlateBrushProperty); private set => SetValue(PlateBrushProperty, value); }

    /// <summary>What is behind the window of this pane; null for none. The owner of it disposes it.</summary>
    internal GlassBackdrop? Behind
    {
        get => _behind;
        set
        {
            if (_behind is not null)
                _behind.Changed -= OnBehindChanged;
            _behind = value;
            if (_behind is not null)
                _behind.Changed += OnBehindChanged;
            OnBehindChanged();
        }
    }

    /// <summary>Glass is drawn now, not the solid look.</summary>
    internal bool ShowsGlass => _glass.Visibility == Visibility.Visible;

    private void OnBehindChanged()
    {
        _brush = _behind?.Picture is { } picture ? new ImageBrush(picture) { Stretch = Stretch.Fill } : null;
        if (_brush is not null)
            _effect.Behind = _brush;
        Aim();
        Paint();
    }

    // The colours and how solid they are.
    private void Paint()
    {
        var glass = !IsSolid && _brush is not null;
        _solid.Visibility = glass ? Visibility.Collapsed : Visibility.Visible;
        _glass.Visibility = glass ? Visibility.Visible : Visibility.Collapsed;
        _plate.Visibility = glass && HasPlate ? Visibility.Visible : Visibility.Collapsed;
        if (!glass)
        {
            PlateBrush = Brushes.Transparent;
            return;
        }

        var ground = Ground;
        _effect.Paint(ground, Transparency, 1 / VisualTreeHelper.GetDpi(this).DpiScaleX, _dimmed ? GlassLook.Brightest : 0);
        var plate = new SolidColorBrush(ground) { Opacity = GlassLook.Plate(Transparency) };
        plate.Freeze();
        _plate.Background = plate;
        PlateBrush = plate;
    }

    private void Cut()
    {
        var radius = Math.Min(Radius, Math.Min(ActualWidth, ActualHeight) / 2);
        _solid.CornerRadius = new CornerRadius(radius);
        _plate.CornerRadius = new CornerRadius(Math.Max(0, radius - PlateInset));
        _effect.Fill(ActualWidth, ActualHeight, radius);
    }

    // Which part of the picture is behind this pane. Runs after every layout of the window, so it only does something when the pane moved.
    internal void Aim()
    {
        if (_brush is null || _behind is not { } behind || behind.Region is not { Width: > 0, Height: > 0 } region || ActualWidth <= 0 || Window.GetWindow(this) is not { } window || !window.IsAncestorOf(this))
            return;
        var place = TransformToAncestor(window).TransformBounds(new Rect(RenderSize));
        _effect.Aim(place, region);
    }

    protected override void OnDpiChanged(DpiScale oldDpi, DpiScale newDpi)
    {
        base.OnDpiChanged(oldDpi, newDpi);
        Paint();
    }
}
