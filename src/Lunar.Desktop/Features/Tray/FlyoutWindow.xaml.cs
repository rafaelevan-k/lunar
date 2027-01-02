using System.Windows;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using Lunar.Desktop.Glass;

namespace Lunar.Desktop.Features.Tray;

/// <summary>The window of one open panel of the tray (ADR-0050). Window mechanics only; <see cref="TrayFlyouts"/> opens, places and closes it.</summary>
public partial class FlyoutWindow : GlassWindow
{
    private static readonly TimeSpan Step = TimeSpan.FromMilliseconds(15);
    private const int MostSteps = 16; // a quarter of a second: then it is shown without glass

    private DispatcherTimer? _waiting;

    public FlyoutWindow()
    {
        InitializeComponent();
        Width = TrayLayout.FlyoutWindowWidth;
        Height = TrayLayout.FlyoutWindowHeight;
        Pane.SizeChanged += (_, _) => FollowBehind();
        Closed += (_, _) =>
        {
            _waiting?.Stop();
            DataContext = null;
        };
    }

    internal override GlassPane Glass => Pane;

    private protected override Rect GlassArea => Pane.ActualWidth > 0 ? Pane.TransformToAncestor(this).TransformBounds(new Rect(Pane.RenderSize)) : Rect.Empty;

    /// <param name="below">It hangs below its icon; else it stands above it.</param>
    internal void SetContent(TrayFlyout flyout, bool below)
    {
        Body.ContentTemplate = (DataTemplate)FindResource(flyout.ToString());
        Pane.VerticalAlignment = below ? VerticalAlignment.Top : VerticalAlignment.Bottom;
    }

    /// <summary>Shows it as soon as it is glass, not solid first and glass a moment later.</summary>
    /// <param name="still">Nothing moves: it is there at once.</param>
    internal void ShowSoftly(bool still)
    {
        Opacity = 0;
        Show();
        var steps = 0;
        _waiting = new DispatcherTimer(DispatcherPriority.Render) { Interval = Step };
        _waiting.Tick += (_, _) =>
        {
            if (!Pane.ShowsGlass && !Pane.IsSolid && ++steps < MostSteps)
                return;
            _waiting?.Stop();
            _waiting = null;
            if (still)
                Opacity = 1;
            else
                BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(140)) { EasingFunction = new QuadraticEase { EasingMode = EasingMode.EaseOut } });
        };
        _waiting.Start();
    }
}
