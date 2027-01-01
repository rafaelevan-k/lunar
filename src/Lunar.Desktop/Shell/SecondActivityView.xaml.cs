using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using Lunar.Desktop.Behaviors;
using Lunar.Desktop.Features.MediaControls;
using Lunar.Desktop.Features.Pomodoro;
using Lunar.Desktop.Resources;

namespace Lunar.Desktop.Shell;

/// <summary>
/// The second running activity as a circle beside the closed island (FE-52, ADR-0037). Presentation only: <see cref="IslandActivityController"/>
/// decides what it shows and <see cref="IslandWindow"/> where it is. It never takes the keyboard. UI thread only.
/// </summary>
public partial class SecondActivityView : Button
{
    private readonly ScaleTransform _size = new(1, 1);
    private readonly TranslateTransform _place = new();

    public SecondActivityView(MediaPillViewModel media, PomodoroPageViewModel focus)
    {
        ArgumentNullException.ThrowIfNull(media);
        ArgumentNullException.ThrowIfNull(focus);
        InitializeComponent();
        MediaFace.DataContext = media;
        FocusFace.DataContext = focus;
        RenderTransform = new TransformGroup { Children = { _size, _place } };
    }

    private Lunar.Desktop.Glass.GlassPane? Glass
    {
        get
        {
            ApplyTemplate();
            return Template.FindName("PART_Glass", this) as Lunar.Desktop.Glass.GlassPane;
        }
    }

    /// <summary>The same glass as the island, or its black while <paramref name="behind"/> is null (FE-78).</summary>
    internal void SetGlass(Lunar.Desktop.Glass.GlassBackdrop? behind, int transparency)
    {
        if (Glass is not { } pane)
            return;
        pane.IsDimmed = true;
        pane.Transparency = transparency;
        if (pane.Behind != behind)
            pane.Behind = behind;
        pane.Visibility = behind is null ? Visibility.Collapsed : Visibility.Visible;
        if (behind is null)
            SetResourceReference(BackgroundProperty, "Lunar.Brush.Background");
        else
            Background = Brushes.Transparent;
    }

    /// <summary>What it shows; <see cref="IslandActivity.Eyes"/> while there is nothing to show.</summary>
    internal IslandActivity Activity { get; private set; }

    /// <summary>Its left edge in the window.</summary>
    internal double Left
    {
        get => _place.X;
        set
        {
            _place.X = value;
            if (Background == Brushes.Transparent)
                Glass?.Aim(); // it moves without a layout
        }
    }

    internal void Show(IslandActivity activity)
    {
        if (Activity == activity)
            return;
        var appears = Activity == IslandActivity.Eyes;
        Activity = activity;
        _size.BeginAnimation(ScaleTransform.ScaleXProperty, null);
        _size.BeginAnimation(ScaleTransform.ScaleYProperty, null);
        if (activity == IslandActivity.Eyes)
        {
            Visibility = Visibility.Collapsed;
            return;
        }

        MediaFace.Visibility = Seen(IslandActivity.MediaPlaying);
        FocusFace.Visibility = Seen(IslandActivity.FocusCountdown);
        TranslateFace.Visibility = Seen(IslandActivity.Translating);
        AutomationProperties.SetName(this, activity switch
        {
            IslandActivity.MediaPlaying => Strings.Get("Second.MediaPlaying"),
            IslandActivity.FocusCountdown => Strings.Get("Second.FocusCountdown"),
            _ => Strings.Get("Second.Translating")
        });
        Visibility = Visibility.Visible;
        if (!appears || Motion.GetReduceMotion(this))
            return;
        var grow = new DoubleAnimation(0.5, 1, TimeSpan.FromMilliseconds(220)) { EasingFunction = new BackEase { EasingMode = EasingMode.EaseOut, Amplitude = 0.4 }, FillBehavior = FillBehavior.Stop };
        _size.BeginAnimation(ScaleTransform.ScaleXProperty, grow);
        _size.BeginAnimation(ScaleTransform.ScaleYProperty, grow);
    }

    private Visibility Seen(IslandActivity activity) => Activity == activity ? Visibility.Visible : Visibility.Collapsed;
}
