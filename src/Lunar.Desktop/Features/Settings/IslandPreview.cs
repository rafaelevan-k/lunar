using System.ComponentModel;
using System.Windows;
using System.Windows.Automation.Peers;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Shapes;
using Lunar.Application.Settings.Models;
using Lunar.Desktop.Behaviors;
using Lunar.Desktop.Features.Eyes;
using Lunar.Desktop.Features.MediaControls;
using Lunar.Desktop.Shell;
using Lunar.Desktop.Themes;

namespace Lunar.Desktop.Features.Settings;

/// <summary>
/// The live picture of the island on top of Appearance (FE-69): the closed island and the open one while music plays, with the style, colour and eyes that
/// are chosen. It is put together from the island's own parts (palette, sizes, outline, line, glow and eyes), so it looks like the real one; a test compares
/// the two. What it shows is made up: no song, notification or note of the user. Everything in it exists only while it is on screen.
/// </summary>
public sealed class IslandPreview : Grid
{
    private const double StageHeight = 128;
    private const double PageHeight = 150; // of the made-up page, without the strip of the eyes

    internal static readonly Color SampleColor = Color.FromRgb(0xE2, 0x4F, 0x86);
    private static readonly Color SampleColor2 = Color.FromRgb(0xFF, 0xB0, 0x5C);
    private static readonly LinearGradientBrush Wallpaper = Frozen(new LinearGradientBrush(
        [new(Color.FromRgb(0x3C, 0x6D, 0xF0), 0), new(Color.FromRgb(0xB5, 0x8C, 0xF5), 0.45), new(Color.FromRgb(0xFF, 0xB3, 0x8A), 0.8), new(Color.FromRgb(0xFF, 0xF1, 0xDC), 1)], new Point(0, 0), new Point(1, 1)));
    private static readonly TimeSpan PopTime = TimeSpan.FromMilliseconds(220);
    private static readonly IEasingFunction PopEase = Frozen(new BackEase { EasingMode = EasingMode.EaseOut, Amplitude = 0.35 });

    private INotifyPropertyChanged? _source;
    private (IslandStyle Style, EyesVisibility Eyes, bool Music, bool Glass, bool HighContrast)? _shown;
    private readonly List<IslandGlass> _panes = [];
    private EyeAnimationController? _blink;
    private IslandGlow? _glow;
    private ResourceDictionary? _surfaces;

    public IslandPreview()
    {
        IsHitTestVisible = false;
        Focusable = false;
        Height = StageHeight;
        ColumnDefinitions.Add(new ColumnDefinition());
        ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(12) });
        ColumnDefinitions.Add(new ColumnDefinition());
        DataContextChanged += (_, _) => Follow();
        IsVisibleChanged += (_, _) => Follow();
    }

    /// <summary>The closed island, or null while the picture is not on screen. For tests.</summary>
    internal Border? Closed { get; private set; }

    /// <summary>The open island. For tests.</summary>
    internal Border? Open { get; private set; }

    /// <summary>The colour behind the open island. For tests.</summary>
    internal IslandGlow? Glow => _glow;

    /// <summary>A timer for the next blink may be pending. For tests.</summary>
    internal bool IsAlive => _blink is { IsRunning: true };

    // Only while it is seen: a model that lives longer than the window must not keep the window.
    private void Follow()
    {
        if (_source is not null)
            _source.PropertyChanged -= OnModelChanged;
        _source = IsVisible ? DataContext as INotifyPropertyChanged : null;
        if (_source is not null)
            _source.PropertyChanged += OnModelChanged;
        Update();
    }

    private void OnModelChanged(object? sender, PropertyChangedEventArgs e) => Update();

    private void Update()
    {
        if (!IsVisible || DataContext is not SettingsViewModel { Look: { } look } model)
        {
            Clear();
            return;
        }

        var wanted = (look.IslandStyle, look.Eyes, look.MusicColors, Glass: look.IslandSurface == IslandSurface.Glass && !model.GlassIsSolid && !SystemParameters.HighContrast, SystemParameters.HighContrast);
        var still = look.ReduceMotion || !SystemParameters.ClientAreaAnimation;
        if (_shown is not { } shown || shown.Style != wanted.IslandStyle || shown.Eyes != wanted.Eyes || shown.Glass != wanted.Glass || shown.HighContrast != wanted.HighContrast)
            Build(look, wanted.Glass, pop: _shown is not null && !still);
        else if (shown.Music != wanted.MusicColors)
            Colour(look.MusicColors, animate: !still);
        _shown = wanted;
        foreach (var pane in _panes)
            pane.Paint(Colors.Black, look.IslandTransparency, 1 / VisualTreeHelper.GetDpi(this).DpiScaleX);
        if (_blink is not null)
            _blink.ReduceMotion = still || !look.EyeAnimationEnabled;
    }

    private void Clear()
    {
        _blink?.Dispose();
        (_blink, _glow, _surfaces, _shown, Closed, Open) = (null, null, null, null, null, null);
        _panes.Clear();
        Children.Clear();
    }

    private void Build(AppearanceSettings look, bool glass, bool pop)
    {
        Clear();
        _blink = new EyeAnimationController(new DispatcherOneShotTimer(), SystemRandomSource.Instance, TimeProvider.System);
        IReadOnlyList<ResourceDictionary> palette = SystemParameters.HighContrast ? [] : IslandPalette.Load();
        if (glass)
            palette = [.. palette, IslandPalette.Glass()];
        var style = look.IslandStyle;

        var idle = Eyes(look.Eyes == EyesVisibility.Never ? EyesArt.Nothing : EyesArt.Eyes);
        Closed = Island(palette, style, IslandLayout.IdleWidthFor(IslandActivity.Eyes, style), IslandLayout.IdleHeightFor(style), IslandActivity.Eyes, idle, glass);

        _glow = new IslandGlow { Visibility = SystemParameters.HighContrast ? Visibility.Collapsed : Visibility.Visible, Grown = 1, IsGlass = glass };
        var open = new Grid();
        var line = IslandOutline.Border(style);
        open.RowDefinitions.Add(new RowDefinition { Height = new GridLength(IslandLayout.IdleHeightFor(style) - line.Top - line.Bottom) });
        open.RowDefinitions.Add(new RowDefinition());
        SetRowSpan(_glow, 2);
        open.Children.Add(_glow);
        open.Children.Add(Eyes(look.Eyes == EyesVisibility.Always ? EyesArt.Eyes : EyesArt.Line));
        var page = Page();
        SetRow(page, 1);
        open.Children.Add(page);
        Open = Island(palette, style, IslandLayout.CardWidth, IslandLayout.IdleHeightFor(style) + PageHeight, IslandActivity.MediaPlaying, open, glass);

        Colour(look.MusicColors, animate: false);

        Show(Closed, 0, style, glass, pop);
        Show(Open, 2, style, glass, pop);
        _blink.Start();
    }

    // The colour of the made-up picture, as IslandWindow.SetMusic gives it to the open island.
    private void Colour(bool on, bool animate)
    {
        if (_glow is null || Open is null || SystemParameters.HighContrast)
            return;
        _glow.SetTint(on ? ArtworkTint.Deepen(SampleColor) : null, animate);
        if (_surfaces is not null)
            Open.Resources.MergedDictionaries.Remove(_surfaces);
        _surfaces = on && !_glow.IsGlass ? IslandWindow.SurfacesFor(Open, SampleColor) : null;
        if (_surfaces is not null)
            Open.Resources.MergedDictionaries.Add(_surfaces);
    }

    private EyesView Eyes(EyesArt art)
    {
        var eyes = new EyesView();
        eyes.ShowArt(art, fade: false);
        if (art == EyesArt.Eyes && _blink is not null)
            eyes.Attach(_blink);
        return eyes;
    }

    // The island at rest as IslandWindow draws it: black, its thin line, its outline.
    private Border Island(IReadOnlyList<ResourceDictionary> palette, IslandStyle style, double width, double height, IslandActivity activity, FrameworkElement content, bool glass)
    {
        var line = IslandOutline.Border(style);
        var island = new Border { Width = width, Height = height, BorderThickness = line, Child = content, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Top };
        foreach (var dictionary in palette)
            island.Resources.MergedDictionaries.Add(dictionary);
        island.SetResourceReference(Border.BackgroundProperty, "Lunar.Brush.Background");
        island.SetResourceReference(Border.BorderBrushProperty, "Lunar.Brush.Border");
        if (palette.Count > 0)
        {
            var brush = new SolidColorBrush(glass ? IslandLine.OnGlass(activity, null, null, SampleColor) : IslandLine.For(activity, null, null, SampleColor));
            brush.Freeze();
            island.BorderBrush = brush;
        }

        var inner = new Size(Math.Max(0, width - line.Left - line.Right), Math.Max(0, height - line.Top - line.Bottom));
        if (style == IslandStyle.Notch)
        {
            var bottom = IslandOutline.NotchBottomRadius(height);
            island.CornerRadius = new CornerRadius(0, 0, bottom, bottom);
            island.Clip = IslandOutline.Notch(width, height, shoulders: !SystemParameters.HighContrast && !glass);
            content.Clip = IslandOutline.Notch(inner.Width, inner.Height, shoulders: !SystemParameters.HighContrast && !glass);
        }
        else
        {
            var radius = (CornerRadius)new StadiumRadiusConverter().Convert(height, typeof(CornerRadius), null, System.Globalization.CultureInfo.InvariantCulture);
            island.CornerRadius = radius;
            content.Clip = new RectangleGeometry(new Rect(inner), radius.TopLeft - line.Left, radius.TopLeft - line.Left);
        }

        if (glass)
        {
            // The glass is as large as the island with its line; what is behind it is the same wallpaper as around it.
            var pane = new IslandGlass { Width = width, Height = height, Visibility = Visibility.Visible, Margin = new Thickness(-line.Left, -line.Top, -line.Right, -line.Bottom), HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top };
            pane.Take(WallpaperPicture, new Rect(-width * 0.15, 0, width * 1.3, height * 1.2));
            pane.Place(new Rect(0, 0, width, height), style == IslandStyle.Notch ? IslandOutline.NotchBottomRadius(height) : island.CornerRadius.TopLeft, style == IslandStyle.Notch);
            _panes.Add(pane);
            island.Background = null;
            island.Child = null;
            island.Child = new Grid { Children = { pane, content } };
        }

        return island;
    }

    // A piece of wallpaper whose top is the top of the screen, with the island at its middle. An island that is too wide for it is drawn smaller.
    private void Show(Border island, int column, IslandStyle style, bool glass, bool pop)
    {
        var fit = new Viewbox
        {
            Child = island,
            StretchDirection = StretchDirection.DownOnly,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Top,
            MaxHeight = StageHeight - 20,
            Margin = style == IslandStyle.Notch ? new Thickness(8, 0, 8, 0) : new Thickness(8, 10, 8, 0)
        };
        var stage = new Border { CornerRadius = new CornerRadius(12), Child = fit };
        if (glass)
            stage.Background = Wallpaper;
        else
            stage.SetResourceReference(Border.BackgroundProperty, "Lunar.Brush.Stage");
        SetColumn(stage, column);
        Children.Add(stage);
        if (!pop)
            return;
        var scale = new ScaleTransform(1, 1);
        fit.RenderTransform = scale;
        fit.RenderTransformOrigin = new Point(0.5, 0);
        var grow = new DoubleAnimation(0.9, 1, PopTime) { EasingFunction = PopEase, FillBehavior = FillBehavior.Stop };
        scale.BeginAnimation(ScaleTransform.ScaleXProperty, grow);
        scale.BeginAnimation(ScaleTransform.ScaleYProperty, grow);
    }

    private static readonly System.Windows.Media.Imaging.BitmapSource WallpaperPicture = Draw();

    private static System.Windows.Media.Imaging.BitmapSource Draw()
    {
        var drawing = new DrawingVisual();
        using (var context = drawing.RenderOpen())
            context.DrawRectangle(Wallpaper, null, new Rect(0, 0, 128, 64));
        var picture = new System.Windows.Media.Imaging.RenderTargetBitmap(128, 64, 96, 96, PixelFormats.Pbgra32);
        picture.Render(drawing);
        return Frozen(picture);
    }

    // A page with a picture, two lines, a time line and three buttons, and not one word.
    private static Grid Page()
    {
        var page = new Grid { Margin = new Thickness(28, 6, 28, 20) };
        page.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        page.ColumnDefinitions.Add(new ColumnDefinition());
        page.Children.Add(new Border
        {
            Width = 112,
            Height = 112,
            CornerRadius = new CornerRadius(18),
            Margin = new Thickness(0, 0, 22, 0),
            Background = Frozen(new LinearGradientBrush(SampleColor2, SampleColor, 60))
        });

        var right = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        SetColumn(right, 1);
        right.Children.Add(Bar("Lunar.Brush.TextPrimary", 12, 130, HorizontalAlignment.Left, 0));
        right.Children.Add(Bar("Lunar.Brush.TextSecondary", 9, 86, HorizontalAlignment.Left, 10));
        var time = new Grid { Margin = new Thickness(0, 16, 0, 0) };
        time.Children.Add(Bar("Lunar.Brush.Control", 5, double.NaN, HorizontalAlignment.Stretch, 0));
        time.Children.Add(Bar("Lunar.Brush.TextPrimary", 5, 64, HorizontalAlignment.Left, 0));
        right.Children.Add(time);
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 14, 0, 0) };
        foreach (var size in new[] { 24, 32, 24 })
        {
            var button = new Ellipse { Width = size, Height = size, Margin = new Thickness(6, 0, 6, 0), VerticalAlignment = VerticalAlignment.Center };
            button.SetResourceReference(Shape.FillProperty, size == 32 ? "Lunar.Brush.TextPrimary" : "Lunar.Brush.ControlHover");
            buttons.Children.Add(button);
        }

        right.Children.Add(buttons);
        page.Children.Add(right);
        return page;

        static Rectangle Bar(string brush, double height, double width, HorizontalAlignment side, double above)
        {
            var bar = new Rectangle { Height = height, Width = width, RadiusX = height / 2, RadiusY = height / 2, HorizontalAlignment = side, Margin = new Thickness(0, above, 0, 0) };
            bar.SetResourceReference(Shape.FillProperty, brush);
            return bar;
        }
    }

    private static T Frozen<T>(T value)
        where T : Freezable
    {
        value.Freeze();
        return value;
    }

    /// <summary>A picture without words: a screen reader passes over it, and over the eyes in it.</summary>
    protected override AutomationPeer OnCreateAutomationPeer() => new Silent(this);

    private sealed class Silent(IslandPreview owner) : FrameworkElementAutomationPeer(owner)
    {
        protected override List<AutomationPeer>? GetChildrenCore() => null;

        protected override bool IsControlElementCore() => false;

        protected override bool IsContentElementCore() => false;
    }
}
