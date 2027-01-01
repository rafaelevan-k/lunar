using System.Windows;
using System.Windows.Interop;

namespace Lunar.Desktop.Shell;

/// <summary>
/// Borderless transparent topmost window that hosts the island pill. Window mechanics only: it never takes
/// activation from the app the user is working in, except while the user explicitly opens it for keyboard use.
/// Business logic and OS calls do not belong here.
/// </summary>
public partial class IslandWindow : Window
{
    public IslandWindow()
    {
        InitializeComponent();

        // Size limits and placement belong to IslandPositionController (FE-03, FE-05); this window only applies them.
        SourceInitialized += OnSourceInitialized;
        Deactivated += OnDeactivated;
        Closed += OnClosed;
        Pill.SizeChanged += OnPillSizeChanged;
        Glow.Faded += OnGlowFaded;
        SizeChanged += OnPlaceChanged;
        LocationChanged += OnPlaceChanged;
        DpiChanged += OnPlaceChanged;
        IsVisibleChanged += OnSeenChanged;
    }

    private Lunar.Desktop.Glass.GlassBackdrop? _behind;
    private int _transparency;
    private bool _glass;

    /// <summary>Where the picture behind the glass comes from (set by the app); without it the island stays black.</summary>
    internal Lunar.Application.Abstractions.Shell.IScreenBackdrop? Backdrop { get; set; }

    /// <summary>The island is drawn as glass now. It is black until the first picture of what is behind it is there.</summary>
    internal bool ShowsGlass { get; private set; }

    /// <summary>What the island is made of (FE-78, ADR-0049): black, or glass that is solid at 0 and clear at 100. Safe in any state. UI thread only.</summary>
    internal void SetSurface(bool glass, int transparency)
    {
        _glass = glass && Backdrop is not null;
        _transparency = transparency;
        if (_glass && _behind is null)
        {
            _behind = new Lunar.Desktop.Glass.GlassBackdrop(Backdrop!, this);
            _behind.Changed += OnBehindChanged;
        }
        else if (!_glass && _behind is not null)
        {
            _behind.Changed -= OnBehindChanged;
            _behind.Dispose();
            _behind = null;
        }

        FollowBehind();
        OnBehindChanged();
    }

    /// <summary>The glass keeps the picture it has until the next <see cref="SetSurface"/>; for photographs in tests.</summary>
    internal void FreezeGlass() => _behind?.Pause();

    private void OnPlaceChanged(object? sender, EventArgs e) => FollowBehind();

    private void OnSeenChanged(object sender, DependencyPropertyChangedEventArgs e) => FollowBehind();

    // Nothing is read while the island is hidden.
    private void FollowBehind()
    {
        if (_behind is null)
            return;
        if (IsVisible)
            _behind.Follow(new Rect(0, 0, ActualWidth, ActualHeight), Lunar.Desktop.Glass.GlassLook.Blur(_transparency));
        else
            _behind.Pause();
    }

    private void OnBehindChanged()
    {
        Pane.Take(_behind);
        var shows = _glass && Pane.HasPicture;
        PaintGlass();
        if (shows == ShowsGlass)
            return;
        ShowsGlass = shows;
        Pane.Visibility = shows ? Visibility.Visible : Visibility.Collapsed;
        Glow.IsGlass = shows;
        if (!_moving)
            PaintPill();
        ApplyPalette();
        PaintGlass(); // in the colours that are there now
        UpdateClip(); // glass has no shoulders
    }

    private void PaintGlass()
    {
        if (_glass)
            Pane.Paint(TryFindResource("Lunar.Color.Background") as System.Windows.Media.Color? ?? System.Windows.Media.Colors.Black, _transparency, 1 / System.Windows.Media.VisualTreeHelper.GetDpi(this).DpiScaleX);
        _second?.SetGlass(_glass && Pane.HasPicture ? _behind : null, _transparency);
    }

    // Not null on glass: the pill takes the pointer, and the glass below it gives Windows something to hit.
    private void PaintPill()
    {
        if (ShowsGlass)
            Pill.Background = System.Windows.Media.Brushes.Transparent;
        else
            Pill.SetResourceReference(System.Windows.Controls.Border.BackgroundProperty, "Lunar.Brush.Background");
    }

    // The Notch blends into the edge of the screen only while it is as black as that.
    private bool HasShoulders => !SystemParameters.HighContrast && !ShowsGlass;

    private Lunar.Application.Settings.Models.IslandStyle _style;

    /// <summary>The outline in use (ADR-0027).</summary>
    internal Lunar.Application.Settings.Models.IslandStyle OutlineStyle => _style;

    /// <summary>
    /// Switches the outline (ADR-0027). The Pill is the stadium with a thin border. The Notch is square on top with shoulders that blend into the screen's edge
    /// and rounded at the bottom; it has no border, because it is meant to look like part of the screen's edge. In High Contrast the Notch keeps a border
    /// on the sides and bottom and has no shoulders, so its outline stays visible. Sizes and content do not change. UI thread only.
    /// </summary>
    internal void ApplyStyle(Lunar.Application.Settings.Models.IslandStyle style)
    {
        _style = style;
        var notch = style == Lunar.Application.Settings.Models.IslandStyle.Notch;
        ApplyPalette();
        Pill.BorderThickness = IslandOutline.Border(style);
        System.Windows.Data.BindingOperations.SetBinding(Pill, System.Windows.Controls.Border.CornerRadiusProperty,
            new System.Windows.Data.Binding(nameof(ActualHeight))
            {
                RelativeSource = new System.Windows.Data.RelativeSource(System.Windows.Data.RelativeSourceMode.Self),
                Converter = notch ? new NotchRadiusConverter() : new StadiumRadiusConverter()
            });
        UpdateClip();
    }

    /// <summary>
    /// Loads the island's own palette and the brushes that use it (set by the app). The island is always black in both styles, whatever the theme
    /// (ADR-0033 §2); High Contrast keeps Windows' colours.
    /// </summary>
    internal Func<IReadOnlyList<ResourceDictionary>>? IslandPalette { get; set; }

    private IReadOnlyList<ResourceDictionary> _palette = [];

    /// <summary>Puts the island's palette over the application's, or takes it away in High Contrast. Safe in any state, also while open. UI thread only.</summary>
    internal void ApplyPalette()
    {
        TintSurfaces(null); // they are mixed from the palette and lie over it
        foreach (var dictionary in _palette)
            Resources.MergedDictionaries.Remove(dictionary);
        _palette = !SystemParameters.HighContrast && IslandPalette is { } load ? load() : [];
        if (ShowsGlass && _palette.Count > 0)
            _palette = [.. _palette, Themes.IslandPalette.Glass()];
        foreach (var dictionary in _palette)
            Resources.MergedDictionaries.Add(dictionary);
        ApplyLine();
        FollowGlow();
    }

    // How bright the surfaces and buttons on the coloured island are: a step lighter than it each, and secondary text keeps 4.5:1 on all of them.
    private static readonly (string Name, double Luminance)[] TintedSurfaces = [("Surface", 0.032), ("Cover", 0.032), ("Control", 0.04), ("ControlHover", 0.049)];

    private System.Windows.Media.Color? _music;
    private System.Windows.Media.Color? _surfaceTint;
    private ResourceDictionary? _surfaces;
    private bool _open;

    /// <summary>
    /// The colour of the music that plays, as in its picture, or null. The open island shows it (ADR-0044): another colour fades over, or is there at once
    /// with reduced motion. The closed island and High Contrast do not. UI thread only.
    /// </summary>
    internal void SetMusic(System.Windows.Media.Color? tint)
    {
        if (tint == _music)
            return;
        _music = tint;
        var still = ViewContent is DependencyObject content && Behaviors.Motion.GetReduceMotion(content);
        Glow.SetTint(tint is { } color ? Features.MediaControls.ArtworkTint.Deepen(color) : null, animate: _open && _palette.Count > 0 && !still);
        FollowGlow();
    }

    private void OnGlowFaded(object? sender, EventArgs e) => FollowGlow();

    private void FollowGlow()
    {
        var open = _open && _palette.Count > 0;
        Glow.Visibility = open && (_music is not null || Glow.IsFading) ? Visibility.Visible : Visibility.Collapsed;
        TintSurfaces(open && !ShowsGlass ? _music : null); // on glass they are a veil over the colour
    }

    // At rest: nothing of a page is seen, or all of it.
    private void SetOpen(bool open)
    {
        _open = open;
        Glow.Grown = open ? 1 : 0;
        FollowGlow();
    }

    // One dictionary for all of them, so the tree is asked only once to look its brushes up again.
    private void TintSurfaces(System.Windows.Media.Color? tint)
    {
        if (tint == _surfaceTint)
            return;
        _surfaceTint = tint;
        if (_surfaces is not null)
            Resources.MergedDictionaries.Remove(_surfaces);
        _surfaces = null;
        if (tint is not { } color)
            return;
        _surfaces = SurfacesFor(this, color);
        Resources.MergedDictionaries.Add(_surfaces);
    }

    /// <summary>The surfaces and buttons of an island that has the colour of the music, mixed from the palette that <paramref name="island"/> has.</summary>
    internal static ResourceDictionary SurfacesFor(FrameworkElement island, System.Windows.Media.Color color)
    {
        var surfaces = new ResourceDictionary();
        foreach (var (name, luminance) in TintedSurfaces)
        {
            if (island.TryFindResource("Lunar.Color." + name) is not System.Windows.Media.Color plain)
                continue;
            var brush = new System.Windows.Media.SolidColorBrush(Features.MediaControls.ArtworkTint.TintSurface(plain, color, luminance));
            brush.Freeze();
            surfaces["Lunar.Brush." + name] = brush;
        }

        return surfaces;
    }

    private IslandActivity _lineActivity;
    private System.Windows.Media.Color? _lineMedia;

    /// <summary>What the thin line around the Pill follows (ADR-0033 §4): the activity, and for media the picture's main colour. UI thread only.</summary>
    internal void SetLine(IslandActivity activity, System.Windows.Media.Color? media)
    {
        _lineActivity = activity;
        _lineMedia = media;
        ApplyLine();
    }

    private void ApplyLine()
    {
        if (_second is not null)
        {
            _second.BorderThickness = new Thickness(Pill.BorderThickness.Left);
            if (_palette.Count == 0)
                _second.SetResourceReference(System.Windows.Controls.Control.BorderBrushProperty, "Lunar.Brush.Border");
            else
                _second.BorderBrush = LineBrush(_second.Activity);
        }

        if (_moving)
            return; // the frame draws the line now; it is put back when the movement ends
        if (_palette.Count == 0)
        {
            Pill.SetResourceReference(System.Windows.Controls.Border.BorderBrushProperty, "Lunar.Brush.Border"); // High Contrast: the system's own outline
            return;
        }

        Pill.BorderBrush = LineBrush(_lineActivity);
    }

    private System.Windows.Media.SolidColorBrush LineBrush(IslandActivity activity)
    {
        var recording = TryFindResource("Lunar.Color.Recording") as System.Windows.Media.Color?;
        var accent = TryFindResource("Lunar.Color.Accent") as System.Windows.Media.Color?;
        var brush = new System.Windows.Media.SolidColorBrush(ShowsGlass ? IslandLine.OnGlass(activity, recording, accent, _lineMedia) : IslandLine.For(activity, recording, accent, _lineMedia));
        brush.Freeze();
        return brush;
    }

    // The Border draws rounded corners but does not cut its content, so the content is cut to the same outline at every size the pill passes through (FE-33).
    private void OnPillSizeChanged(object sender, SizeChangedEventArgs e) => UpdateClip();

    private void UpdateClip()
    {
        PlaceSecond();
        if (_moving)
        {
            DrawOutline(); // cut to the moving outline instead
            return;
        }

        if (_style == Lunar.Application.Settings.Models.IslandStyle.Notch)
        {
            // The pill itself is cut to the Notch (which also keeps clicks off the shoulders' empty corners), and the content to the inside of its border.
            Pane.Place(Resting(), IslandOutline.NotchBottomRadius(Pill.ActualHeight), notch: true);
            var outline = IslandOutline.Notch(Pill.ActualWidth, Pill.ActualHeight, HasShoulders);
            Pill.Clip = outline;
            var inner = Pill.BorderThickness;
            var content = IslandOutline.Notch(Math.Max(0, Pill.ActualWidth - inner.Left - inner.Right), Math.Max(0, Pill.ActualHeight - inner.Bottom), HasShoulders);
            ViewHost.Clip = content;
            Glow.Clip = ShowsGlass ? IslandOutline.Notch(Math.Max(0, Pill.ActualWidth - (2 * GlassRim)), Math.Max(0, Pill.ActualHeight - GlassRim), false, GlassRim) : content;
            return;
        }

        Pill.Clip = null;
        Pane.Place(Resting(), Pill.CornerRadius.TopLeft, notch: false);
        var border = Pill.BorderThickness;
        var width = Math.Max(0, Pill.ActualWidth - border.Left - border.Right);
        var height = Math.Max(0, Pill.ActualHeight - border.Top - border.Bottom);
        var radius = Math.Max(0, Pill.CornerRadius.TopLeft - border.Left);
        var clip = new System.Windows.Media.RectangleGeometry(new Rect(0, 0, width, height), radius, radius);
        clip.Freeze();
        ViewHost.Clip = clip;
        Glow.Clip = ShowsGlass ? Rounded(Within(new Rect(0, 0, width, height)), Math.Max(0, radius - GlassRim)) : clip;
    }

    private Rect Resting() => new(new Point(System.Windows.Media.VisualTreeHelper.GetOffset(Pill).X, 0), new Size(Pill.ActualWidth, Pill.ActualHeight));

    // The colour of the music leaves the light edge of the glass free.
    private const double GlassRim = 1.5;

    private static Rect Within(Rect rect) => new(rect.X + GlassRim, rect.Y + GlassRim, Math.Max(0, rect.Width - (2 * GlassRim)), Math.Max(0, rect.Height - (2 * GlassRim)));

    /// <summary>
    /// The island's outline on the desktop in physical pixels, or null while the window is not on screen. The transparent rest of the window is
    /// not part of it: a click there belongs to the app behind. UI thread only.
    /// </summary>
    internal Lunar.Application.Shell.Models.PixelRect? Outline()
    {
        if (!IsVisible || PresentationSource.FromVisual(Pill) is null)
            return null;

        var shape = _moving ? MovingOutline() : new Rect(0, 0, Pill.ActualWidth, Pill.ActualHeight);
        var from = Pill.PointToScreen(shape.TopLeft);
        var to = Pill.PointToScreen(shape.BottomRight);
        var left = (int)Math.Floor(from.X);
        var top = (int)Math.Floor(from.Y);
        return new Lunar.Application.Shell.Models.PixelRect(left, top,
            Math.Max(0, (int)Math.Ceiling(to.X) - left), Math.Max(0, (int)Math.Ceiling(to.Y) - top));
    }

    /// <summary>The pill itself, for what can be dropped on it.</summary>
    internal UIElement PillElement => Pill;

    /// <summary>Space between the closed pill and the circle of a second activity (ADR-0037).</summary>
    internal const double SecondGap = 6;

    private SecondActivityView? _second;

    /// <summary>The circle beside the closed pill. Call once. UI thread only.</summary>
    internal void AttachSecond(SecondActivityView second)
    {
        ArgumentNullException.ThrowIfNull(second);
        _second = second;
        SecondHost.Content = second;
        PaintGlass();
        ApplyLine();
        PlaceSecond();
    }

    /// <summary>Is there room for the circle beside a pill of this width?</summary>
    internal bool HasRoomForSecond(double idleWidth, double idleHeight) => (idleWidth / 2) + SecondGap + idleHeight <= PanelSize.Width / 2;

    // Beside the outline as it is now, so the circle moves along when the pill gets wider or narrower. Only drawn elsewhere: no layout.
    private void PlaceSecond()
    {
        if (_second is null)
            return;
        var outline = _moving ? MovingOutline().Width : Pill.ActualWidth;
        _second.Left = IslandLayout.MotionRoom + (PanelSize.Width / 2) + (outline / 2) + SecondGap;
    }

    /// <summary>Raised after <see cref="ViewContent"/> is replaced, so the owner can measure the new content.</summary>
    public event EventHandler? ViewContentChanged;

    /// <summary>The single place later features present their content.</summary>
    public object? ViewContent
    {
        get => ViewHost.Content;
        set
        {
            ViewHost.Content = value;
            ViewContentChanged?.Invoke(this, EventArgs.Empty);
        }
    }

    /// <summary>
    /// The size, in device-independent units, the island wants for its current content within the available space.
    /// It measures the content plus the pill's border, not the pill itself, so a size the pill is given while it
    /// animates never changes the size the window asks for.
    /// </summary>
    internal Size MeasureContent(Size available)
    {
        var border = Pill.BorderThickness;
        var chromeWidth = border.Left + border.Right;
        var chromeHeight = border.Top + border.Bottom;

        // WPF reuses a cached measurement for an element whose own layout is unchanged, so a change deep inside
        // the content would be missed. The tree is small, so every element is invalidated to force a real measure.
        InvalidateMeasureDeep(ViewHost);
        ViewHost.Measure(new Size(Math.Max(0, available.Width - chromeWidth), Math.Max(0, available.Height - chromeHeight)));
        return new Size(ViewHost.DesiredSize.Width + chromeWidth, ViewHost.DesiredSize.Height + chromeHeight);
    }

    private readonly IslandSpring _width = new(0);
    private readonly IslandSpring _height = new(0);
    private bool _moving;
    private double _lengthPeriod;
    private double _damping;
    private Size _stage;
    private Size _closed;
    private Size _from;
    private bool _arrived;
    private TimeSpan? _lastFrame;
    private Action? _onArrived;
    private Action? _onSettled;

    /// <summary>The outline is moving, or on its last small swing.</summary>
    internal bool IsMoving => _moving;

    /// <summary>The outline's size now: the moving one, or the pill at rest.</summary>
    internal Size OutlineSize => _moving ? MovingOutline().Size : new Size(Pill.ActualWidth, Pill.ActualHeight);

    /// <summary>The panel's size: the window without the room for the spring.</summary>
    internal Size PanelSize { get; private set; } = new(IslandLayout.IdleWidth, IslandLayout.IdleHeight);

    private double? _card;

    /// <summary>The open outline's size: the panel, or a card that is narrower than the window in the Notch (ADR-0036).</summary>
    internal Size OpenSize => _card is { } width ? new Size(width, PanelSize.Height) : PanelSize;

    /// <summary>
    /// Moves the outline to <paramref name="to"/>, centred at the top, on a spring (ADR-0035). The content gets the size of
    /// <paramref name="stage"/> once and keeps it, so no frame needs a new layout; only the outline that cuts it moves. While a movement runs it
    /// turns around from where it is, with the speed it has; otherwise it starts at <paramref name="rest"/>. <paramref name="arrived"/> is called
    /// when the outline first reaches its target, which is when the island can be used, and <paramref name="settled"/> when it rests. A newer
    /// call replaces both. UI thread only.
    /// </summary>
    /// <param name="closed">The closed pill's size: where the content's own growth counts from.</param>
    internal void MovePill(Size rest, Size to, Size stage, Size closed, IslandMotion motion, Action arrived, Action settled)
    {
        ArgumentNullException.ThrowIfNull(motion);
        ArgumentNullException.ThrowIfNull(arrived);
        ArgumentNullException.ThrowIfNull(settled);
        if (!_moving)
        {
            _width.Place(rest.Width);
            _height.Place(rest.Height);
        }

        _from = new Size(Math.Max(0, _width.Value), Math.Max(0, _height.Value));
        _width.Target = to.Width;
        _height.Target = to.Height;
        _lengthPeriod = motion.Period;
        _damping = motion.Damping;
        _stage = stage;
        _closed = closed;
        _arrived = false;
        _onArrived = arrived;
        _onSettled = settled;
        PlacePill(stage.Width, stage.Height);
        if (!_moving)
        {
            _moving = true;
            _lastFrame = null;
            // The frame draws the shape from now on; the pill keeps its border thickness, so the content does not shift by a pixel.
            Pill.Background = null;
            Pill.BorderBrush = null;
            Pill.Clip = null;
            System.Windows.Media.CompositionTarget.Rendering += OnRendering;
        }

        _open = OpenSize.Height - closed.Height > 1; // the movement shows or hides a page; otherwise only the closed pill changes its width
        FollowGlow();
        (ViewContent as IIslandMotionContent)?.BeginMotion(); // also when a movement turns around: the pages may only now be shown
        DrawOutline();
    }

    private void OnRendering(object? sender, EventArgs e)
    {
        var now = ((System.Windows.Media.RenderingEventArgs)e).RenderingTime;
        if (now == _lastFrame)
            return; // WPF can ask more than once for the same frame
        var seconds = _lastFrame is { } last ? (now - last).TotalSeconds : 1.0 / 60;
        _lastFrame = now;
        Advance(seconds);
    }

    /// <summary>One frame. Tests call it with their own time.</summary>
    internal void Advance(double seconds)
    {
        if (!_moving)
            return;
        _width.Step(seconds, _lengthPeriod * IslandMotion.WidthLead, _damping);
        _height.Step(seconds, _lengthPeriod, _damping);
        var settled = _width.IsSettled && _height.IsSettled;
        if (settled)
        {
            _width.Place(_width.Target);
            _height.Place(_height.Target);
        }

        DrawOutline();
        if (!_arrived && (settled || (HasArrived(_width, _from.Width) && HasArrived(_height, _from.Height))))
        {
            _arrived = true;
            _onArrived?.Invoke(); // may start another movement, which clears _arrived again
        }

        if (settled && _arrived && _moving)
        {
            var done = _onSettled;
            // The pill takes the outline's final size before anyone resizes the window: Windows can show a frame in the middle of that, and the pill
            // would still be as wide as the panel in it.
            PlacePill(_width.Target, _height.Target);
            StopMoving();
            done?.Invoke();
        }
    }

    // Within 2 DIP of the target, or past it: the shape looks finished and the rest is the last small swing. The width is ahead, so it may already be
    // swinging when the height arrives.
    private static bool HasArrived(IslandSpring spring, double from) =>
        Math.Abs(spring.Value - spring.Target) < 2 || (spring.Value - spring.Target) * (from - spring.Target) < 0;

    private void StopMoving()
    {
        if (!_moving)
            return;
        _moving = false;
        System.Windows.Media.CompositionTarget.Rendering -= OnRendering;
        _onArrived = _onSettled = null;
        MovingFrame.Clear();
        PaintPill();
        ApplyLine();
        (ViewContent as IIslandMotionContent)?.EndMotion();
        UpdateClip();
    }

    // In the pill's own coordinates: centred, the top edge fixed, never outside the room the window has for it.
    private Rect MovingOutline()
    {
        var width = Math.Clamp(_width.Value, 1, Math.Max(1, _stage.Width + (2 * IslandLayout.MotionRoom)));
        var height = Math.Clamp(_height.Value, 1, Math.Max(1, Math.Max(_stage.Height, _height.Target) + IslandLayout.MotionRoom));
        return new Rect((_stage.Width - width) / 2, 0, width, height);
    }

    private void DrawOutline()
    {
        var shape = MovingOutline();
        var border = Pill.BorderThickness;
        var fill = ShowsGlass ? null : TryFindResource("Lunar.Brush.Background") as System.Windows.Media.Brush;
        var left = System.Windows.Media.VisualTreeHelper.GetOffset(Pill).X;
        var stroke = _palette.Count == 0 ? TryFindResource("Lunar.Brush.Border") as System.Windows.Media.Brush : LineBrush(_lineActivity);
        var inner = new Rect(shape.X, 0, Math.Max(0, shape.Width - border.Left - border.Right), Math.Max(0, shape.Height - border.Top - border.Bottom));
        System.Windows.Media.Geometry? clip, glow;
        if (_style == Lunar.Application.Settings.Models.IslandStyle.Notch)
        {
            var shoulders = HasShoulders;
            Pane.Place(new Rect(left + shape.X, 0, shape.Width, shape.Height), IslandOutline.NotchBottomRadius(shape.Height), notch: true);
            var outline = IslandOutline.Notch(shape.Width, shape.Height, shoulders, shape.X - border.Left);
            MovingFrame.Draw(outline, fill, outline, stroke, border.Left);
            clip = IslandOutline.Notch(inner.Width, inner.Height, shoulders, inner.X);
            glow = IslandOutline.Notch(Math.Max(0, inner.Width - (2 * GlassRim)), Math.Max(0, inner.Height - GlassRim), false, inner.X + GlassRim);
        }
        else
        {
            var radius = Math.Min(shape.Height / 2, StadiumRadiusConverter.MaxRadius);
            var half = border.Left / 2;
            Pane.Place(new Rect(left + shape.X, 0, shape.Width, shape.Height), radius, notch: false);
            // The frame lies inside the border, so its zero is one border further in than the pill's.
            var line = Rounded(new Rect(shape.X - border.Left + half, half - border.Top, Math.Max(0, shape.Width - border.Left), Math.Max(0, shape.Height - border.Top)), radius);
            MovingFrame.Draw(line, fill, line, stroke, border.Left);
            clip = Rounded(inner, Math.Max(0, radius - border.Left));
            glow = Rounded(Within(inner), Math.Max(0, radius - border.Left - GlassRim));
        }

        ViewHost.Clip = clip;
        Glow.Clip = ShowsGlass ? glow : clip;
        PlaceSecond();
        var travel = OpenSize.Height - _closed.Height;
        var grown = travel > 1 ? (_height.Value - _closed.Height) / travel : 0; // only the closed pill changes its width: no page is seen
        Glow.Grown = grown;
        (ViewContent as IIslandMotionContent)?.Move(grown, _stage.Width > 0 ? shape.Width / _stage.Width : 1);
    }

    private static System.Windows.Media.RectangleGeometry Rounded(Rect rect, double radius)
    {
        var geometry = new System.Windows.Media.RectangleGeometry(rect, radius, radius);
        geometry.Freeze();
        return geometry;
    }

    private void PlacePill(double width, double height)
    {
        Pill.HorizontalAlignment = HorizontalAlignment.Center;
        Pill.VerticalAlignment = VerticalAlignment.Top;
        Pill.Width = width;
        Pill.Height = height;
    }

    /// <summary>
    /// Gives a pill that is at rest an explicit size, so it keeps that size when the window is resized next. Without
    /// this, enlarging the window for an expansion would stretch the pill to full size for a moment before the
    /// animation starts. Does nothing when the pill already has an explicit (animating) size.
    /// </summary>
    internal void HoldPill(double width, double height)
    {
        if (!double.IsNaN(Pill.Width) && !double.IsNaN(Pill.Height))
            return;
        PlacePill(width, height);
    }

    /// <summary>Reduced motion: the pill has its new size at once.</summary>
    internal void PlaceOutline(Size size)
    {
        StopMoving();
        PlacePill(size.Width, size.Height);
        SetOpen(size.Height > IslandLayout.IdleHeight + 1);
    }

    /// <summary>Stops any movement. An idle pill rests at its own size in the middle of the window; an expanded one fills the window.</summary>
    internal void ResetPill(bool idle, double idleWidth = IslandLayout.IdleWidth, double idleHeight = IslandLayout.IdleHeight)
    {
        StopMoving(); // a replaced movement is never reported
        SetOpen(!idle);
        if (idle)
        {
            PlacePill(idleWidth, idleHeight);
            return;
        }

        if (_card is not null)
        {
            PlacePill(OpenSize.Width, OpenSize.Height);
            return;
        }

        Pill.ClearValue(WidthProperty);
        Pill.ClearValue(HeightProperty);
        Pill.HorizontalAlignment = HorizontalAlignment.Stretch;
        Pill.VerticalAlignment = VerticalAlignment.Stretch;
    }

    private static void InvalidateMeasureDeep(DependencyObject node)
    {
        if (node is UIElement element)
            element.InvalidateMeasure();
        for (var i = 0; i < System.Windows.Media.VisualTreeHelper.GetChildrenCount(node); i++)
            InvalidateMeasureDeep(System.Windows.Media.VisualTreeHelper.GetChild(node, i));
    }

    /// <summary>Applies the allowed range and the chosen size of the island in device-independent units. The window adds the room for the spring.</summary>
    /// <param name="card">The width of the card that is shown instead of the panel, or null.</param>
    internal void ApplySize(IslandLayoutLimits limits, double width, double height, bool expanded, double? card = null)
    {
        var resting = !_moving && _card is not null && card is not null;
        PanelSize = new Size(width, height);
        _card = card;
        if (resting)
            PlacePill(OpenSize.Width, OpenSize.Height); // an open card follows a new display or scale
        const double sides = 2 * IslandLayout.MotionRoom;
        var below = expanded ? IslandLayout.MotionRoom : 0;
        Pill.Margin = new Thickness(IslandLayout.MotionRoom, 0, IslandLayout.MotionRoom, below);
        MinWidth = limits.MinWidth + sides;
        MinHeight = limits.MinHeight + below;
        MaxWidth = limits.MaxWidth + sides;
        MaxHeight = limits.MaxHeight + below;
        width += sides;
        height += below;
        if (Width != width)
            Width = width;
        if (Height != height)
            Height = height;
        PlaceSecond();
    }

    /// <summary>
    /// Explicit keyboard/tray activation (ADR-0007): temporarily allows activation, takes focus, and goes back
    /// to non-activating as soon as the window loses focus.
    /// </summary>
    public void OpenForKeyboard()
    {
        var handle = new WindowInteropHelper(this).EnsureHandle();
        NonActivatingWindowStyle.Remove(handle);
        Show();
        Activate();
        Focus();
    }

    /// <summary>
    /// The pointer is over a place where the user may type (the Notes page, FE-31): the island may be activated by the next click, so the
    /// click itself brings the keyboard here. Activation by a click is always allowed by Windows, whereas activating the window from code
    /// after a click on a non-activating window can be refused (the keys then kept going to the other app). Call
    /// <see cref="EndTypingHover"/> when the pointer leaves.
    /// </summary>
    internal void BeginTypingHover()
    {
        var handle = new WindowInteropHelper(this).Handle;
        if (handle != IntPtr.Zero)
            NonActivatingWindowStyle.Remove(handle);
    }

    /// <summary>The pointer left without the island being activated: it goes back to never taking activation (ADR-0007).</summary>
    internal void EndTypingHover()
    {
        var handle = new WindowInteropHelper(this).Handle;
        if (handle != IntPtr.Zero && !IsActive)
            NonActivatingWindowStyle.Apply(handle);
    }

    private void OnSourceInitialized(object? sender, EventArgs e) =>
        NonActivatingWindowStyle.Apply(new WindowInteropHelper(this).Handle);

    private void OnDeactivated(object? sender, EventArgs e) =>
        NonActivatingWindowStyle.Apply(new WindowInteropHelper(this).Handle);

    private void OnClosed(object? sender, EventArgs e)
    {
        SourceInitialized -= OnSourceInitialized;
        Deactivated -= OnDeactivated;
        Closed -= OnClosed;
        Pill.SizeChanged -= OnPillSizeChanged;
        Glow.Faded -= OnGlowFaded;
        SizeChanged -= OnPlaceChanged;
        LocationChanged -= OnPlaceChanged;
        DpiChanged -= OnPlaceChanged;
        IsVisibleChanged -= OnSeenChanged;
        SetSurface(glass: false, _transparency);
        StopMoving();
    }
}
