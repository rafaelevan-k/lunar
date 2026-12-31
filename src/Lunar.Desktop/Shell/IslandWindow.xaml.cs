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
    }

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
        foreach (var dictionary in _palette)
            Resources.MergedDictionaries.Remove(dictionary);
        _palette = !SystemParameters.HighContrast && IslandPalette is { } load ? load() : [];
        foreach (var dictionary in _palette)
            Resources.MergedDictionaries.Add(dictionary);
        ApplyLine();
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
        if (_palette.Count == 0)
        {
            Pill.SetResourceReference(System.Windows.Controls.Border.BorderBrushProperty, "Lunar.Brush.Border"); // High Contrast: the system's own outline
            return;
        }

        var brush = new System.Windows.Media.SolidColorBrush(IslandLine.For(_lineActivity,
            TryFindResource("Lunar.Color.Recording") as System.Windows.Media.Color?, TryFindResource("Lunar.Color.Accent") as System.Windows.Media.Color?, _lineMedia));
        brush.Freeze();
        Pill.BorderBrush = brush;
    }

    // The Border draws rounded corners but does not cut its content, so the content is cut to the same outline at every size the pill passes through (FE-33).
    private void OnPillSizeChanged(object sender, SizeChangedEventArgs e) => UpdateClip();

    private void UpdateClip()
    {
        if (_style == Lunar.Application.Settings.Models.IslandStyle.Notch)
        {
            // The pill itself is cut to the Notch (which also keeps clicks off the shoulders' empty corners), and the content to the inside of its border.
            var outline = IslandOutline.Notch(Pill.ActualWidth, Pill.ActualHeight, shoulders: !SystemParameters.HighContrast);
            Pill.Clip = outline;
            var inner = Pill.BorderThickness;
            var content = IslandOutline.Notch(Math.Max(0, Pill.ActualWidth - inner.Left - inner.Right), Math.Max(0, Pill.ActualHeight - inner.Bottom), shoulders: !SystemParameters.HighContrast);
            ViewHost.Clip = content;
            return;
        }

        Pill.Clip = null;
        var border = Pill.BorderThickness;
        var width = Math.Max(0, Pill.ActualWidth - border.Left - border.Right);
        var height = Math.Max(0, Pill.ActualHeight - border.Top - border.Bottom);
        var radius = Math.Max(0, Pill.CornerRadius.TopLeft - border.Left);
        var clip = new System.Windows.Media.RectangleGeometry(new Rect(0, 0, width, height), radius, radius);
        clip.Freeze();
        ViewHost.Clip = clip;
    }

    /// <summary>
    /// The island's outline on the desktop in physical pixels, or null while the window is not on screen. The transparent rest of the window is
    /// not part of it: a click there belongs to the app behind. UI thread only.
    /// </summary>
    internal Lunar.Application.Shell.Models.PixelRect? Outline()
    {
        if (!IsVisible || PresentationSource.FromVisual(Pill) is null)
            return null;

        var from = Pill.PointToScreen(new Point(0, 0));
        var to = Pill.PointToScreen(new Point(Pill.ActualWidth, Pill.ActualHeight));
        var left = (int)Math.Floor(from.X);
        var top = (int)Math.Floor(from.Y);
        return new Lunar.Application.Shell.Models.PixelRect(left, top,
            Math.Max(0, (int)Math.Ceiling(to.X) - left), Math.Max(0, (int)Math.Ceiling(to.Y) - top));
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

    private int _pillAnimation;

    /// <summary>
    /// Glides the pill to <paramref name="toWidth"/> x <paramref name="toHeight"/>, centred at the top, and calls
    /// <paramref name="completed"/> when it arrives. It starts from the live size when an animation is running (a
    /// reversal, so there is no jump) and from <paramref name="restWidth"/> x <paramref name="restHeight"/> otherwise:
    /// the pill's rendered size cannot be trusted at that point, because resizing the window re-lays it out at once. A newer call replaces a running one; the replaced
    /// animation's completion is never reported. With a zero <paramref name="duration"/> the pill jumps and
    /// <paramref name="completed"/> is not called (the caller completes at once).
    /// </summary>
    internal void AnimatePill(double restWidth, double restHeight, double toWidth, double toHeight, TimeSpan duration, Action completed)
    {
        ArgumentNullException.ThrowIfNull(completed);
        var version = ++_pillAnimation;
        // While animating, the explicit size is the live animated value; at rest it is unset.
        var from = double.IsNaN(Pill.Width) || double.IsNaN(Pill.Height) ? new Size(restWidth, restHeight) : new Size(Pill.Width, Pill.Height);

        Pill.HorizontalAlignment = HorizontalAlignment.Center;
        Pill.VerticalAlignment = VerticalAlignment.Top;
        Pill.BeginAnimation(WidthProperty, null);
        Pill.BeginAnimation(HeightProperty, null);
        Pill.Width = toWidth;
        Pill.Height = toHeight;
        if (duration <= TimeSpan.Zero)
            return;

        var ease = new System.Windows.Media.Animation.CubicEase { EasingMode = System.Windows.Media.Animation.EasingMode.EaseInOut };
        var width = new System.Windows.Media.Animation.DoubleAnimation(from.Width, toWidth, duration)
        {
            EasingFunction = ease,
            FillBehavior = System.Windows.Media.Animation.FillBehavior.HoldEnd
        };
        var height = new System.Windows.Media.Animation.DoubleAnimation(from.Height, toHeight, duration)
        {
            EasingFunction = ease,
            FillBehavior = System.Windows.Media.Animation.FillBehavior.HoldEnd
        };
        height.Completed += (_, _) =>
        {
            if (version == _pillAnimation) // a replaced animation is never reported
                completed();
        };
        Pill.BeginAnimation(WidthProperty, width);
        Pill.BeginAnimation(HeightProperty, height);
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
        Pill.HorizontalAlignment = HorizontalAlignment.Center;
        Pill.VerticalAlignment = VerticalAlignment.Top;
        Pill.Width = width;
        Pill.Height = height;
    }

    /// <summary>Stops any animation. An idle pill rests at its own size in the middle of the window; an expanded one fills the window.</summary>
    internal void ResetPill(bool idle, double idleWidth = IslandLayout.IdleWidth, double idleHeight = IslandLayout.IdleHeight)
    {
        _pillAnimation++; // invalidates a running animation's completion
        Pill.BeginAnimation(WidthProperty, null);
        Pill.BeginAnimation(HeightProperty, null);
        if (idle)
        {
            Pill.HorizontalAlignment = HorizontalAlignment.Center;
            Pill.VerticalAlignment = VerticalAlignment.Top;
            Pill.Width = idleWidth;
            Pill.Height = idleHeight;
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

    /// <summary>Applies the allowed range and the chosen size in device-independent units.</summary>
    internal void ApplySize(IslandLayoutLimits limits, double width, double height)
    {
        MinWidth = limits.MinWidth;
        MinHeight = limits.MinHeight;
        MaxWidth = limits.MaxWidth;
        MaxHeight = limits.MaxHeight;
        if (Width != width)
            Width = width;
        if (Height != height)
            Height = height;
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
    }
}
