using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Lunar.Desktop.Behaviors;
using Lunar.Desktop.Controls;
using Lunar.Desktop.Features.Eyes;
using Lunar.Desktop.Navigation;

namespace Lunar.Desktop.Shell;

/// <summary>
/// What the island window shows (FE-11): the eyes in a fixed strip at the top, which is the whole idle pill and stays
/// clickable when expanded, and the page swiper below it. The swiper does not take input unless the island is expanded.
/// While the island grows or shrinks (ADR-0035) the pages keep their final layout: they are drawn once as a picture that is as wide as the
/// outline and appears from 40 % of the growth, so they never reflow at the in-between sizes.
/// Must be used on the UI thread.
/// </summary>
public sealed class IslandShellView : Grid, IIslandMotionContent, IDisposable
{
    private readonly IslandViewModel _viewModel;
    private readonly EyesView _eyes;
    private readonly ConfettiBurst _confetti = new();
    private readonly ContentControl _idleActivity = new()
    {
        Focusable = false,
        IsTabStop = false,
        Visibility = Visibility.Collapsed,
        HorizontalAlignment = HorizontalAlignment.Center
    };
    private readonly ScaleTransform _pageScale = new(1, 1);
    private double _idleInset;
    private double _idleBorder = 1;
    private bool _reduceMotion;
    private bool _moving;
    private bool _disposed;

    public IslandShellView(EyesView eyes, SwiperView swiper, IslandViewModel viewModel, bool reduceMotion)
    {
        ArgumentNullException.ThrowIfNull(eyes);
        ArgumentNullException.ThrowIfNull(swiper);
        ArgumentNullException.ThrowIfNull(viewModel);
        _viewModel = viewModel;
        _eyes = eyes;
        _reduceMotion = reduceMotion;
        Swiper = swiper;

        // The eyes strip is exactly the idle pill: its height minus the pill's one-pixel border on each side.
        RowDefinitions.Add(new RowDefinition { Height = new GridLength(IslandLayout.IdleHeight - 2) });
        RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        SetRow(eyes, 0);
        SetRow(swiper, 1);
        Children.Add(eyes);
        swiper.RenderTransformOrigin = new Point(0.5, 0);
        swiper.RenderTransform = _pageScale;
        SetRow(_idleActivity, 0);
        Children.Add(_idleActivity);
        Children.Add(swiper);

        // The island's recoverable error, in place under the pages; it takes no room while there is no error.
        Error = new InlineError();
        Error.SetBinding(InlineError.MessageProperty, new System.Windows.Data.Binding(nameof(IslandViewModel.ErrorMessage)) { Source = viewModel });
        Error.SetBinding(InlineError.DismissCommandProperty, new System.Windows.Data.Binding(nameof(IslandViewModel.DismissErrorCommand)) { Source = viewModel });
        SetRow(Error, 2);
        Children.Add(Error);

        // The celebration layer covers everything and takes no input.
        SetRowSpan(_confetti, 3);
        Children.Add(_confetti);

        // Every reusable control below reads reduced motion from here.
        Motion.SetReduceMotion(this, reduceMotion);

        Apply();
        ApplyIdleWidth();
        viewModel.PropertyChanged += OnViewModelChanged;
    }

    public SwiperView Swiper { get; }

    /// <summary>
    /// The outline changed (ADR-0027): the strip above the pages is the collapsed pill's height inside its border, what the collapsed island shows keeps
    /// clear of the Notch's shoulders, and the open Notch shows its pages as tabs along the top. UI thread only.
    /// </summary>
    public void SetStyle(Lunar.Application.Settings.Models.IslandStyle style, double idleHeight, Thickness border)
    {
        var notch = style == Lunar.Application.Settings.Models.IslandStyle.Notch;
        RowDefinitions[0].Height = new GridLength(Math.Max(0, idleHeight - border.Top - border.Bottom));
        _idleInset = notch ? IslandOutline.Shoulder + 4 : 0;
        _idleBorder = border.Left;
        ApplyIdleWidth();
        Swiper.SetNotchChrome(notch);
    }

    /// <summary>The motion setting changed (ADR-0016): the shell, its pages and every control below follow it at once. UI thread only.</summary>
    public void SetReduceMotion(bool reduceMotion)
    {
        _reduceMotion = reduceMotion;
        Motion.SetReduceMotion(this, reduceMotion);
        Swiper.SetReduceMotion(reduceMotion);
    }

    /// <summary>
    /// Something good happened (a conversion finished): the eyes smile, and while the island is open a little confetti bursts. Reduced motion
    /// keeps the smile and drops the confetti and the hop. Must be called on the UI thread.
    /// </summary>
    public void Celebrate()
    {
        if (_disposed)
            return;
        _eyes.Celebrate();
        if (_viewModel.IsExpanded)
            _confetti.Burst();
    }

    public InlineError Error { get; }

    /// <summary>What the collapsed island shows instead of the eyes (ADR-0024); null for the eyes. It never shows while the island is open. UI thread only.</summary>
    public void SetIdleActivity(FrameworkElement? view)
    {
        if (ReferenceEquals(_idleActivity.Content, view))
            return;
        _idleActivity.Content = view;
        ApplyIdleActivity();
    }

    private void ApplyIdleActivity()
    {
        var show = _idleActivity.Content is not null && _viewModel.State is IslandVisualState.Idle or IslandVisualState.Collapsing;
        _idleActivity.Visibility = show ? Visibility.Visible : Visibility.Collapsed;

        // Hidden rather than collapsed keeps the row's layout; either way the timers of the eyes stop while they are not seen.
        _eyes.Visibility = show ? Visibility.Hidden : Visibility.Visible;
    }

    public void Dispose()
    {
        if (_disposed)
            return;
        _disposed = true;
        _viewModel.PropertyChanged -= OnViewModelChanged;
    }

    /// <summary>One page per title that only shows the title: stand-ins that the real pages replace.</summary>
    public static IReadOnlyList<FrameworkElement> CreatePlaceholderPages(IReadOnlyList<string> titles)
    {
        ArgumentNullException.ThrowIfNull(titles);
        var pages = new List<FrameworkElement>();
        foreach (var title in titles)
        {
            var text = new TextBlock
            {
                Text = title,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center
            };
            text.SetResourceReference(StyleProperty, "Lunar.Text.Title");
            pages.Add(new Border { Child = text });
        }

        return pages;
    }

    // What the closed island shows is as wide as the closed pill, also while the outline around it is still larger (ADR-0035).
    private void ApplyIdleWidth() =>
        _idleActivity.Width = Math.Max(0, _viewModel.IdleWidth - (2 * (_idleInset + _idleBorder)));

    void IIslandMotionContent.BeginMotion()
    {
        _moving = true;
        if (Swiper.Visibility == Visibility.Visible && Swiper.CacheMode is null)
            Swiper.CacheMode = new BitmapCache { RenderAtScale = VisualTreeHelper.GetDpi(this).DpiScaleX, SnapsToDevicePixels = true };
    }

    void IIslandMotionContent.Move(double grown, double scale)
    {
        if (!_viewModel.IsExpandedLayout)
            return; // only the closed pill changes its width; the pages are not shown
        Swiper.Opacity = Math.Clamp((grown - IslandMotion.ContentFrom) / (1 - IslandMotion.ContentFrom), 0, 1);
        _pageScale.ScaleX = _pageScale.ScaleY = scale;
    }

    void IIslandMotionContent.EndMotion()
    {
        _moving = false;
        Swiper.CacheMode = null; // sharp text again
        _pageScale.ScaleX = _pageScale.ScaleY = 1;
        Apply();
    }

    private void OnViewModelChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (_disposed)
            return;
        if (e.PropertyName == nameof(IslandViewModel.IsExpanded))
        {
            Apply();
        }
        else if (e.PropertyName == nameof(IslandViewModel.State))
        {
            ApplyIdleActivity();
            Apply();
        }
        else if (e.PropertyName == nameof(IslandViewModel.IdleWidth))
        {
            ApplyIdleWidth();
        }
    }

    private void Apply()
    {
        // FE-25: while the island is only the pill the pages are Hidden, not just transparent. Hidden still measures (the window sizes the
        // expanded island from the pages), but nothing below is drawn, hit-tested or announced, and every IsVisible-aware animation
        // (loading placeholders, an indeterminate progress bar of a conversion running in the background) stops until the island opens.
        // Visible again as soon as the expansion starts, before the page appears.
        Swiper.Visibility = _viewModel.IsExpandedLayout ? Visibility.Visible : Visibility.Hidden;
        Swiper.IsHitTestVisible = _viewModel.IsExpanded;
        if (_moving)
            return; // the movement decides how much of the pages is seen

        // Without a movement (reduced motion) the pages are there or not. A movement that is about to start takes over from here.
        if (_viewModel.IsExpanded)
            Swiper.Opacity = 1;
        else if (_reduceMotion || _viewModel.State is IslandVisualState.Idle or IslandVisualState.Expanding)
            Swiper.Opacity = 0;
    }
}
