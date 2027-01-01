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
    private readonly TravelLayer _travel = new();
    private Rect _travelFrom; // in the idle activity
    private Rect _travelTo; // in the pages or the card at rest
    private (TravelEnd End, Rect Place)? _leavingCard; // from the middle of the top edge
    private double? _travelStart; // how far the island had grown when a journey from the card began
    private readonly ContentControl _card = new()
    {
        Focusable = false,
        IsTabStop = false,
        Visibility = Visibility.Collapsed,
        VerticalAlignment = VerticalAlignment.Top
    };
    private IReadOnlyDictionary<IslandActivity, FrameworkElement> _cards = new Dictionary<IslandActivity, FrameworkElement>();
    private readonly ContentControl _idleActivity = new()
    {
        Focusable = false,
        IsTabStop = false,
        Visibility = Visibility.Hidden,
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
        _card.RenderTransformOrigin = new Point(0.5, 0);
        _card.RenderTransform = _pageScale;
        _card.KeyDown += OnCardKeyDown;
        SetRow(_card, 1);
        Children.Add(_card);

        // The island's recoverable error, in place under the pages; it takes no room while there is no error.
        Error = new InlineError();
        Error.SetBinding(InlineError.MessageProperty, new System.Windows.Data.Binding(nameof(IslandViewModel.ErrorMessage)) { Source = viewModel });
        Error.SetBinding(InlineError.DismissCommandProperty, new System.Windows.Data.Binding(nameof(IslandViewModel.DismissErrorCommand)) { Source = viewModel });
        SetRow(Error, 2);
        Children.Add(Error);

        // What travels between the closed island and its page is drawn over both.
        SetRowSpan(_travel, 3);
        Children.Add(_travel);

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
        _card.Margin = notch ? new Thickness(IslandOutline.Shoulder, 0, IslandOutline.Shoulder, 0) : new Thickness(0);
        Swiper.SetNotchChrome(notch);
    }

    /// <summary>The small cards the island can open instead of its pages (ADR-0036). Call once, on the UI thread.</summary>
    public void SetCards(IReadOnlyDictionary<IslandActivity, FrameworkElement> cards)
    {
        ArgumentNullException.ThrowIfNull(cards);
        _cards = cards;
    }

    /// <summary>The card that is shown, or null while the island shows its pages.</summary>
    internal FrameworkElement? ShownCard => _viewModel.Card is { } activity ? _cards.GetValueOrDefault(activity) : null;

    // What the open island shows below the eyes: the card or the pages.
    private FrameworkElement Front => ShownCard is null ? Swiper : _card;

    // Left and Right lead from the card to the pages; a slider in the card has already used them for itself.
    private void OnCardKeyDown(object sender, System.Windows.Input.KeyEventArgs e)
    {
        if (e.Handled || System.Windows.Input.Keyboard.Modifiers != System.Windows.Input.ModifierKeys.None || e.Key is not (System.Windows.Input.Key.Left or System.Windows.Input.Key.Right))
            return;
        if (!_viewModel.ShowPages())
            return;
        e.Handled = true;
        Swiper.Focus();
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

    private Lunar.Application.Settings.Models.EyesVisibility _eyesShown;

    /// <summary>When the eyes are shown (ADR-0043). Applies at once. UI thread only.</summary>
    public void SetEyes(Lunar.Application.Settings.Models.EyesVisibility when)
    {
        _eyesShown = when;
        ApplyEyes();
    }

    // On the way to open the strip already looks as it does when open, and the other way round.
    private void ApplyEyes()
    {
        var open = _viewModel.State is not (IslandVisualState.Idle or IslandVisualState.Collapsing);
        _eyes.ShowArt(_eyesShown switch
        {
            Lunar.Application.Settings.Models.EyesVisibility.Always => EyesArt.Eyes,
            Lunar.Application.Settings.Models.EyesVisibility.Never => open ? EyesArt.Line : EyesArt.Nothing,
            _ => open ? EyesArt.Line : EyesArt.Eyes
        });
    }

    /// <summary>What the collapsed island shows instead of the eyes (ADR-0024); null for the eyes. It never shows while the island is open. UI thread only.</summary>
    public void SetIdleActivity(FrameworkElement? view)
    {
        if (ReferenceEquals(_idleActivity.Content, view))
            return;
        _travel.End(); // a journey from what was shown before is over
        _idleActivity.Content = view;
        ApplyIdleActivity();
    }

    private void ApplyIdleActivity()
    {
        ApplyEyes();
        var show = _idleActivity.Content is not null && _viewModel.State is IslandVisualState.Idle or IslandVisualState.Collapsing;

        // Hidden rather than collapsed keeps the layout, so what travels to a page knows where it starts; timers and bars stop either way.
        _idleActivity.Visibility = show ? Visibility.Visible : Visibility.Hidden;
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
        BeginTravel(); // before the page becomes a picture, so the picture is drawn once, without the element
        var front = Front;
        if (front.Visibility == Visibility.Visible && front.CacheMode is null)
            front.CacheMode = new BitmapCache { RenderAtScale = VisualTreeHelper.GetDpi(this).DpiScaleX, SnapsToDevicePixels = true };
    }

    void IIslandMotionContent.Move(double grown, double scale)
    {
        if (!_viewModel.IsExpandedLayout)
            return; // only the closed pill changes its width; the pages are not shown
        var seen = Math.Clamp((grown - IslandMotion.ContentFrom) / (1 - IslandMotion.ContentFrom), 0, 1);
        Front.Opacity = seen;
        _pageScale.ScaleX = _pageScale.ScaleY = scale;

        // The eyes take the place of a picture or a time that is just leaving, so they come in with the page instead of on top of it.
        _eyes.Opacity = _idleActivity.Content is not null && _viewModel.State == IslandVisualState.Expanding ? seen : 1;

        // The other way round, what the pill shows comes in when the page has nearly gone, and not on top of it. What travels is drawn apart from it.
        _idleActivity.Opacity = Math.Clamp((IslandMotion.PillFrom - grown) / IslandMotion.PillFrom, 0, 1);
        if (_travel.IsTravelling)
            DrawTravel(grown, scale);
    }

    // ADR-0035 §9: only when the closed island and the page both show the same thing. A movement that turns around starts again from the same two places,
    // so the copy stays where it is.
    private void BeginTravel()
    {
        _travel.End();
        var leaving = _leavingCard;
        _leavingCard = null;
        _travelStart = null;
        if (!_viewModel.IsExpandedLayout || (ShownCard ?? Swiper.CurrentPage) is not ITravelEndSource { TravelEnd: { } page })
            return;
        UpdateLayout(); // the panel has just got its size
        if (!page.Element.IsVisible || RestingPlaceOf(page.Element) is not { } to)
            return;
        _travelTo = to;
        if (leaving is { } card && card.End.Kind == page.Kind)
        {
            _travelFrom = card.Place;
            _travelStart = double.NaN; // the first frame says where
            _travel.Begin(card.End, page);
        }
        else if (_idleActivity.Content is ITravelEndSource { TravelEnd: { } pill } && pill.Kind == page.Kind)
        {
            _travelFrom = pill.Element.TransformToAncestor(_idleActivity).TransformBounds(new Rect(pill.Element.RenderSize));
            _travelFrom.Offset(-_idleActivity.ActualWidth / 2, 0);
            _travel.Begin(pill, page);
        }
    }

    private void DrawTravel(double grown, double scale)
    {
        if (_travelStart is { } start)
        {
            if (double.IsNaN(start))
                _travelStart = start = Math.Min(grown, 0.99);
            grown = (grown - start) / (1 - start);
            if (grown >= 1)
            {
                _travel.End(); // no state says that the panel has arrived
                return;
            }
        }

        var from = _travelFrom;
        from.Offset(ActualWidth / 2, 0);
        // The page grows from the middle of its top edge. The copy heads for the page's final place and joins the page as it is drawn on the way there;
        // heading for the small page from the start would make the time shrink before it grows.
        scale = 1 + ((scale - 1) * Math.Clamp(grown, 0, 1));
        var front = Front;
        var middle = front.ActualWidth / 2;
        var top = VisualTreeHelper.GetOffset(front);
        var to = new Rect(top.X + middle + ((_travelTo.X - middle) * scale), top.Y + (_travelTo.Y * scale), _travelTo.Width * scale, _travelTo.Height * scale);
        _travel.Draw(from, to, grown, scale);
    }

    private Rect? RestingPlaceOf(FrameworkElement element) => ShownCard is null
        ? Swiper.RestingPlaceOf(element)
        : element.TransformToAncestor(_card).TransformBounds(new Rect(element.RenderSize));

    // The card is about to be replaced by the pages: remember where its picture or time is.
    private void RememberCard()
    {
        _leavingCard = null;
        if (_reduceMotion || _card.Content is not ITravelEndSource { TravelEnd: { } end } || !end.Element.IsVisible)
            return;
        var place = end.Element.TransformToAncestor(this).TransformBounds(new Rect(end.Element.RenderSize));
        place.Offset(-ActualWidth / 2, 0);
        _leavingCard = (end, place);
    }

    private void ShowCard()
    {
        if (ShownCard is { } card)
        {
            _card.Content = card;
        }
        else if (_viewModel.IsExpanded)
        {
            _card.CacheMode = null;
            RememberCard();
        }

        Apply();
    }

    /// <summary>For tests.</summary>
    internal TravelLayer Travel => _travel;

    void IIslandMotionContent.EndMotion()
    {
        _moving = false;
        _travel.End();
        _eyes.ClearValue(OpacityProperty);
        _idleActivity.ClearValue(OpacityProperty);
        Swiper.CacheMode = null; // sharp text again
        _card.CacheMode = null;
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
            if (_viewModel.State is IslandVisualState.Expanded or IslandVisualState.Idle)
                _travel.End(); // arrived: the page can be used, and swiped, from now on
        }
        else if (e.PropertyName == nameof(IslandViewModel.Card))
        {
            ShowCard();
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
        // A card (ADR-0036) takes the pages' place: they are collapsed, so the window is only as high as the card.
        var shown = _viewModel.IsExpandedLayout ? Visibility.Visible : Visibility.Hidden;
        var front = Front;
        Swiper.Visibility = ReferenceEquals(front, Swiper) ? shown : Visibility.Collapsed;
        _card.Visibility = ReferenceEquals(front, _card) ? shown : Visibility.Collapsed;
        front.IsHitTestVisible = _viewModel.IsExpanded;
        if (_moving)
            return; // the movement decides how much of the pages is seen

        // Without a movement (reduced motion) the pages are there or not. A movement that is about to start takes over from here.
        if (_viewModel.IsExpanded)
            front.Opacity = 1;
        else if (_reduceMotion || _viewModel.State is IslandVisualState.Idle or IslandVisualState.Expanding)
            front.Opacity = 0;
    }
}
