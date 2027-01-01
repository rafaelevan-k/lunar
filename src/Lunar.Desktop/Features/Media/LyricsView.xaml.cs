using System.ComponentModel;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using Lunar.Desktop.Accessibility;
using Lunar.Desktop.Behaviors;
using Lunar.Desktop.Resources;

namespace Lunar.Desktop.Features.MediaControls;

/// <summary>
/// The lyrics panel (FE-62). Presentation only: it keeps the sung line in the middle, smoothly or at once with reduced motion, and hands a
/// chosen line to <see cref="LyricsViewModel.SeekTo"/>. After the user scrolled it waits a little before it follows the song again.
/// </summary>
public partial class LyricsView : UserControl
{
    private const long HandsOffMilliseconds = 4000;

    // ScrollViewer's own offset cannot be animated; this one can, and passes each value on.
    private static readonly DependencyProperty ScrollOffsetProperty = DependencyProperty.Register(
        "ScrollOffset", typeof(double), typeof(LyricsView), new PropertyMetadata(0.0, OnScrollOffsetChanged));

    private LyricsViewModel? _model;
    private long _handsOffUntil;
    private bool _placing;
    private bool _sayAnswer;

    public LyricsView()
    {
        InitializeComponent();
        DataContextChanged += OnModelChanged;
        LineList.SizeChanged += (_, _) => PlaceSoon();
        LineList.IsVisibleChanged += (_, _) => PlaceSoon();
    }

    /// <summary>The panel was closed with the keyboard, and the button that had it is gone.</summary>
    public event EventHandler? CloseRequested;

    /// <summary>Gives the keyboard to the button that closes the panel.</summary>
    internal void FocusCloseButton() => CloseButton.Focus();

    private ScrollViewer? Scroller => LineList.Template?.FindName("Scroller", LineList) as ScrollViewer;

    private void OnModelChanged(object sender, DependencyPropertyChangedEventArgs e)
    {
        if (_model is not null)
            _model.PropertyChanged -= OnModelPropertyChanged;
        _model = e.NewValue as LyricsViewModel;
        if (_model is not null)
            _model.PropertyChanged += OnModelPropertyChanged;
        SayTiming();
        PlaceSoon();
    }

    private void OnModelPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        switch (e.PropertyName)
        {
            case nameof(LyricsViewModel.Lines):
                _handsOffUntil = 0; // another song: what the user scrolled to is gone
                PlaceSoon();
                break;
            case nameof(LyricsViewModel.SungIndex):
                if (!_placing && Environment.TickCount64 >= _handsOffUntil)
                    Follow(animate: !Motion.GetReduceMotion(this));
                break;
            case nameof(LyricsViewModel.IsOpen):
                _sayAnswer = _model?.IsOpen == true;
                Dispatcher.BeginInvoke(DispatcherPriority.Background, new Action(SayAnswer)); // the state may be an old song's until then
                break;
            case nameof(LyricsViewModel.IsTimingOpen):
                SayTiming();
                break;
            case nameof(LyricsViewModel.State):
                if (TimingRow.IsKeyboardFocusWithin || TimingButton.IsKeyboardFocused)
                    FocusCloseButton(); // those are gone with the song
                SayAnswer();
                break;
        }
    }

    // ---- the sung line in the middle -----------------------------------------------------------------------------------

    // New lines, another size or a panel that just appeared: the room above and below changes first, then the line is placed without moving.
    private void PlaceSoon()
    {
        if (_placing)
            return;
        _placing = true;
        Dispatcher.BeginInvoke(DispatcherPriority.Loaded, new Action(Place));
    }

    private void Place()
    {
        _placing = false;
        if (_model is not { HasLines: true } || !LineList.IsVisible)
            return;

        // Half a panel of room before the first and after the last line, so that they can be in the middle too.
        var room = _model.IsTimed ? Math.Max(0, Math.Floor(LineList.ActualHeight / 2) - 14) : 0;
        LineList.Padding = new Thickness(0, room, 0, room);
        if (LineList.SelectedIndex < 0 && LineList.Items.Count > 0)
            LineList.SelectedIndex = 0; // the Tab key needs an item to land on
        LineList.UpdateLayout();
        if (Environment.TickCount64 >= _handsOffUntil)
            Follow(animate: false);
    }

    private void Follow(bool animate)
    {
        if (_model is null || Scroller is not { } scroller)
            return;

        var target = 0.0;
        if (_model.SungIndex >= 0)
        {
            if (LineList.ItemContainerGenerator.ContainerFromIndex(_model.SungIndex) is not FrameworkElement { ActualHeight: > 0 } line)
                return;
            var middle = line.TranslatePoint(new Point(0, line.ActualHeight / 2), scroller).Y + scroller.VerticalOffset;
            target = Math.Clamp(middle - (scroller.ViewportHeight / 2), 0, scroller.ScrollableHeight);
        }

        if (!animate || !IsVisible)
        {
            StopAt(target);
            scroller.ScrollToVerticalOffset(target);
            return;
        }

        var from = scroller.VerticalOffset;
        SetValue(ScrollOffsetProperty, target); // where it rests when the animation is over
        BeginAnimation(ScrollOffsetProperty, new DoubleAnimation(from, target, _model.MoveTime)
        {
            EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut },
            FillBehavior = FillBehavior.Stop
        });
    }

    private void StopAt(double offset)
    {
        SetValue(ScrollOffsetProperty, offset);
        BeginAnimation(ScrollOffsetProperty, null);
    }

    private static void OnScrollOffsetChanged(DependencyObject d, DependencyPropertyChangedEventArgs e) =>
        ((LyricsView)d).Scroller?.ScrollToVerticalOffset((double)e.NewValue);

    private void OnUserScroll(object sender, MouseWheelEventArgs e) => HandsOff();

    private void HandsOff()
    {
        _handsOffUntil = Environment.TickCount64 + HandsOffMilliseconds;
        if (Scroller is { } scroller)
            StopAt(scroller.VerticalOffset);
    }

    // ---- choosing a line -----------------------------------------------------------------------------------------------

    private void OnLinesKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key is Key.Up or Key.Down or Key.PageUp or Key.PageDown or Key.Home or Key.End)
            HandsOff();
    }

    // The keyboard enters the list at the line that is sung, not at the top of the song.
    private void OnLinesGettingFocus(object sender, KeyboardFocusChangedEventArgs e)
    {
        if (LineList.IsKeyboardFocusWithin || Mouse.LeftButton == MouseButtonState.Pressed || _model is not { SungIndex: >= 0 } model)
            return;
        if (LineList.ItemContainerGenerator.ContainerFromIndex(model.SungIndex) is not ListBoxItem sung || ReferenceEquals(e.NewFocus, sung))
            return;
        e.Handled = true;
        Dispatcher.BeginInvoke(DispatcherPriority.Input, new Action(() => sung.Focus()));
    }

    private void OnLineClicked(object sender, MouseButtonEventArgs e) => Choose(sender);

    private void OnLineKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key is Key.Enter or Key.Space)
            e.Handled = Choose(sender);
    }

    private bool Choose(object item)
    {
        if (_model is null || item is not ListBoxItem { DataContext: LyricsLine line } || !_model.SeekTo(line))
            return false;
        _handsOffUntil = 0; // the song goes there, so the panel does too
        return true;
    }

    // ---- buttons that are gone once pressed ----------------------------------------------------------------------------

    private void OnCloseClick(object sender, RoutedEventArgs e)
    {
        if (sender is UIElement { IsKeyboardFocused: true })
            CloseRequested?.Invoke(this, EventArgs.Empty);
    }

    private void OnAnswerClick(object sender, RoutedEventArgs e)
    {
        if (sender is UIElement { IsKeyboardFocused: true })
            Dispatcher.BeginInvoke(DispatcherPriority.Input, new Action(FocusCloseButton));
    }

    // ---- shifting the lines --------------------------------------------------------------------------------------------

    // The words are read once the press has done its work.
    private void OnShiftClick(object sender, RoutedEventArgs e)
    {
        _handsOffUntil = 0; // the user wants to see what it does
        Dispatcher.BeginInvoke(DispatcherPriority.Input, new Action(() =>
        {
            if (_model is { } model)
                LiveAnnouncer.Announce(this, model.ShiftText, "Lunar.LyricsShift");
        }));
    }

    private void OnResetShiftClick(object sender, RoutedEventArgs e)
    {
        if (ResetShiftButton.IsKeyboardFocused)
            EarlierButton.Focus(); // the button is gone once pressed
        OnShiftClick(sender, e);
    }

    private void SayTiming() =>
        AutomationProperties.SetItemStatus(TimingButton, Strings.Get(_model?.IsTimingOpen == true ? "Lyrics.Shown" : "Lyrics.Hidden"));

    // ---- screen reader -------------------------------------------------------------------------------------------------

    // Says once what opening the panel led to. Later songs and the sung line stay silent: they would talk over the music.
    private void SayAnswer()
    {
        if (!_sayAnswer || _model is not { IsLoading: false } model)
            return;
        _sayAnswer = false;
        var words = model.State switch
        {
            LyricsState.NotAllowed => model.Explanation,
            LyricsState.NoneFound => Strings.Get("Lyrics.NoneFound"),
            LyricsState.Failed => Strings.Get("Lyrics.Failed"),
            _ => Strings.Get("Lyrics.Ready")
        };
        LiveAnnouncer.Announce(this, words, "Lunar.Lyrics");
    }
}
