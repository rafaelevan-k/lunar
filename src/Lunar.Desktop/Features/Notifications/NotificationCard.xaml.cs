using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using Lunar.Desktop.Behaviors;

namespace Lunar.Desktop.Features.Notifications;

/// <summary>
/// The card of one notification (FE-61, ADR-0045). The next one drops in from above while the last one slides down and fades. Presentation only:
/// <see cref="Shell.IslandNotifications"/> decides what it shows and for how long. UI thread only.
/// </summary>
public partial class NotificationCard : UserControl
{
    internal static readonly TimeSpan DropTime = TimeSpan.FromMilliseconds(350);

    // More than the height of a face: the two never lie on each other, not even half way.
    private const double DropHeight = 78;

    private static readonly DependencyProperty DropProperty = DependencyProperty.Register(
        "Drop", typeof(double), typeof(NotificationCard), new PropertyMetadata(1.0, (card, e) => ((NotificationCard)card).Place((double)e.NewValue)));

    private readonly TranslateTransform _now = new();
    private readonly TranslateTransform _before = new();

    public NotificationCard()
    {
        InitializeComponent();
        Now.RenderTransform = _now;
        Before.RenderTransform = _before;
    }

    /// <summary>The card was clicked, or invoked by a screen reader.</summary>
    internal event Action? Clicked;

    /// <summary>What it shows, or null.</summary>
    internal NotificationFace? Face => Now.Content as NotificationFace;

    /// <summary>What is still leaving, or null.</summary>
    internal NotificationFace? Leaving => Before.Content as NotificationFace;

    /// <param name="drop">It takes the place of the one shown now, in view of the user.</param>
    internal void Show(NotificationFace face, bool drop)
    {
        ArgumentNullException.ThrowIfNull(face);
        BeginAnimation(DropProperty, null);
        var moves = drop && Now.Content is not null && !Motion.GetReduceMotion(this);
        Fill(Before, moves ? Face : null);
        Fill(Now, face);
        AutomationProperties.SetName(OpenButton, face.Spoken);
        if (!moves)
        {
            Place(1);
            return;
        }

        var fall = new DoubleAnimation(0, 1, DropTime) { EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }, FillBehavior = FillBehavior.Stop };
        fall.Completed += (_, _) =>
        {
            if (!ReferenceEquals(Now.Content, face))
                return; // the next one is already falling
            Fill(Before, null);
            Place(1);
        };
        Place(0);
        BeginAnimation(DropProperty, fall);
    }

    /// <summary>Forgets the text; nothing of a notification stays after its card.</summary>
    internal void Clear()
    {
        BeginAnimation(DropProperty, null);
        Fill(Before, null);
        Fill(Now, null);
        Place(1);
        AutomationProperties.SetName(OpenButton, string.Empty);
    }

    /// <summary>How far the change has come, from 0 to 1.</summary>
    internal void Place(double arrived)
    {
        _now.Y = (arrived - 1) * DropHeight;
        Now.Opacity = Math.Clamp(arrived, 0, 1);
        _before.Y = arrived * DropHeight;
        Before.Opacity = Math.Clamp(1 - (1.6 * arrived), 0, 1);
    }

    private static void Fill(ContentPresenter place, NotificationFace? face)
    {
        place.Content = face;
        place.Visibility = face is null ? Visibility.Collapsed : Visibility.Visible;
    }

    /// <summary>For tests: as a click.</summary>
    internal void RequestClick() => Clicked?.Invoke();

    private void OnClick(object sender, RoutedEventArgs e) => Clicked?.Invoke();
}
