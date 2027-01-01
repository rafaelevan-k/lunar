using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Lunar.Application.Settings.Models;
using Lunar.Desktop.Controls;
using Lunar.Desktop.Features.Cards;
using Lunar.Desktop.Features.Eyes;
using Lunar.Desktop.Navigation;
using Lunar.Desktop.Shell;
using Xunit;
using static Lunar.Desktop.UITests.Shell.IslandLookTests;

namespace Lunar.Desktop.UITests.Shell;

// FE-51 (ADR-0036): the small card of a running activity, in the real window with the real pages. How it feels is the owner's manual check.
public sealed class ActivityCardTests
{
    private static readonly Color Picture = Color.FromRgb(60, 20, 110);

    private static void Start(Rig rig, IslandActivity activity)
    {
        switch (activity)
        {
            case IslandActivity.Recording:
                rig.Record(true);
                break;
            case IslandActivity.FocusCountdown:
                rig.RunFocus(true);
                break;
            default:
                rig.Play(Song(Picture));
                break;
        }

        rig.Rest();
    }

    private static void Finish(Rig rig, IslandVisualState state)
    {
        Pump(() =>
        {
            rig.Window.Advance(1.0 / 120);
            return rig.Island.State == state && !rig.Window.IsMoving;
        });
        rig.Settle();
    }

    private static FrameworkElement Part(FrameworkElement view, string name) => (FrameworkElement)view.FindName(name);

    [Theory]
    [InlineData(IslandStyle.Pill, IslandActivity.MediaPlaying, IslandPage.Media)]
    [InlineData(IslandStyle.Pill, IslandActivity.FocusCountdown, IslandPage.Pomodoro)]
    [InlineData(IslandStyle.Pill, IslandActivity.Recording, IslandPage.Notes)]
    [InlineData(IslandStyle.Notch, IslandActivity.MediaPlaying, IslandPage.Media)]
    [InlineData(IslandStyle.Notch, IslandActivity.FocusCountdown, IslandPage.Pomodoro)]
    [InlineData(IslandStyle.Notch, IslandActivity.Recording, IslandPage.Notes)]
    internal void AClickOpensTheCardAndItsButtonLeadsToThePage(IslandStyle style, IslandActivity activity, IslandPage page) => RunOnSta(() =>
    {
        using var rig = new Rig(reduceMotion: false);
        rig.UseStyle(style);
        Start(rig, activity);
        var left = rig.Window.Left;
        var width = rig.Window.Width;

        rig.Clicks.Open(activity);
        Finish(rig, IslandVisualState.Expanded);

        var card = Assert.IsType<ActivityCard>(rig.Cards[activity], exactMatch: false);
        Assert.Same(card, rig.Shell.ShownCard);
        Assert.True(card.IsVisible);
        Assert.False(rig.Shell.Swiper.IsVisible);
        Assert.Equal(380, rig.Window.OpenSize.Width);
        Assert.InRange(rig.Window.OpenSize.Height, 110, 200);
        Assert.Equal(380d, rig.PillBorder.ActualWidth);
        Assert.InRange(rig.PillBorder.ActualHeight, rig.Window.OpenSize.Height - 1, rig.Window.OpenSize.Height + 1); // rounded to a pixel
        Assert.Equal((left, width), (rig.Window.Left, rig.Window.Width)); // the window never moves sideways

        // Everything on the card is inside it.
        foreach (var button in Buttons(card))
        {
            var place = button.TransformToAncestor(rig.PillBorder).TransformBounds(new Rect(button.RenderSize));
            Assert.True(new Rect(8, 0, 364, rig.PillBorder.ActualHeight).Contains(place), $"{button.Name} at {place}");
            Assert.NotEqual(string.Empty, AutomationProperties.GetName(button) + (button.Content as string));
        }

        ((Button)Part(card, "AllPagesButton")).Command.Execute(null);
        Assert.Equal(IslandVisualState.Expanded, rig.Island.State); // still open: nothing closes and opens again
        Finish(rig, IslandVisualState.Expanded);

        Assert.Null(rig.Shell.ShownCard);
        Assert.False(card.IsVisible);
        Assert.True(rig.Shell.Swiper.IsVisible);
        Assert.Equal(1, rig.Shell.Swiper.Opacity);
        Assert.Equal((int)page, rig.Navigation.SelectedIndex);
        Assert.Equal(rig.Window.PanelSize, rig.Window.OpenSize);
        Assert.InRange(rig.PillBorder.ActualHeight, 309, 400);
        Assert.Equal((left, width), (rig.Window.Left, rig.Window.Width));
        if (activity == IslandActivity.Recording)
            Assert.True(rig.NotesHost.IsRecordsShown);

        rig.Island.Toggle();
        Finish(rig, IslandVisualState.Idle);
    });

    private static IEnumerable<Button> Buttons(DependencyObject root)
    {
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
        {
            var child = VisualTreeHelper.GetChild(root, i);
            if (child is Button { IsVisible: true } button)
                yield return button;
            foreach (var inner in Buttons(child))
                yield return inner;
        }
    }

    [Fact]
    public void WithTheSwitchOffAClickOpensThePanel() => RunOnSta(() =>
    {
        using var rig = new Rig();
        rig.CardsOn = false;
        Start(rig, IslandActivity.MediaPlaying);

        rig.Clicks.Open(IslandActivity.MediaPlaying);
        Finish(rig, IslandVisualState.Expanded);

        Assert.Null(rig.Shell.ShownCard);
        Assert.True(rig.Shell.Swiper.IsVisible);
        Assert.Equal((int)IslandPage.Media, rig.Navigation.SelectedIndex);
    });

    [Fact]
    public void AClickOnTheEyesAlwaysOpensThePanelAlsoAfterACard() => RunOnSta(() =>
    {
        using var rig = new Rig();
        Start(rig, IslandActivity.MediaPlaying);
        rig.Clicks.Open(IslandActivity.MediaPlaying);
        Finish(rig, IslandVisualState.Expanded);
        rig.Island.Collapse(); // Escape, the eyes or a click elsewhere
        Finish(rig, IslandVisualState.Idle);
        Assert.Null(rig.Island.Card);

        rig.Island.Toggle();
        Finish(rig, IslandVisualState.Expanded);
        Assert.True(rig.Shell.Swiper.IsVisible);
        Assert.Equal(rig.Window.PanelSize, new Size(rig.PillBorder.ActualWidth, rig.PillBorder.ActualHeight));
    });

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void TheCardClosesWhenItsActivityEnds(bool reduceMotion) => RunOnSta(() =>
    {
        foreach (var activity in new[] { IslandActivity.Recording, IslandActivity.FocusCountdown, IslandActivity.MediaPlaying })
        {
            using var rig = new Rig(reduceMotion: reduceMotion);
            Start(rig, activity);
            rig.Clicks.Open(activity);
            Finish(rig, IslandVisualState.Expanded);

            if (activity == IslandActivity.Recording)
                Wait(rig.Recording.StopAsync());
            else if (activity == IslandActivity.FocusCountdown)
                Wait(rig.FocusService.StopAsync());
            else
                rig.Media.SetSessions([]);

            Finish(rig, IslandVisualState.Idle);
            Assert.Null(rig.Island.Card);
        }
    });

    [Fact]
    public void AnEndingActivityLeavesTheWholePanelOpen() => RunOnSta(() =>
    {
        using var rig = new Rig();
        Start(rig, IslandActivity.FocusCountdown);
        rig.Clicks.Open(IslandActivity.FocusCountdown);
        Finish(rig, IslandVisualState.Expanded);
        Assert.True(rig.Island.ShowPages());

        rig.RunFocus(false);
        Assert.Equal(IslandVisualState.Expanded, rig.Island.State);
    });

    [Theory]
    [InlineData(Key.Left)]
    [InlineData(Key.Right)]
    public void AnArrowKeyLeadsFromTheCardToThePages(Key key) => RunOnSta(() =>
    {
        using var rig = new Rig();
        Start(rig, IslandActivity.FocusCountdown);
        rig.Clicks.Open(IslandActivity.FocusCountdown);
        Finish(rig, IslandVisualState.Expanded);
        var button = Part(rig.Cards[IslandActivity.FocusCountdown], "PauseButton");

        button.RaiseEvent(new KeyEventArgs(Keyboard.PrimaryDevice, PresentationSource.FromVisual(button)!, 0, key) { RoutedEvent = UIElement.KeyDownEvent });

        Assert.Null(rig.Shell.ShownCard);
        Assert.True(rig.Shell.Swiper.IsVisible);
        Assert.Equal((int)IslandPage.Pomodoro, rig.Navigation.SelectedIndex); // the page of the activity, not its neighbour
    });

    [Fact]
    public void ThePictureTravelsToTheCardAndFromTheCardToThePage() => RunOnSta(() =>
    {
        using var rig = new Rig(reduceMotion: false);
        rig.UseStyle(IslandStyle.Notch); // the card is narrower than the panel here
        Start(rig, IslandActivity.MediaPlaying);
        var frame = Part(rig.Cards[IslandActivity.MediaPlaying], "ArtworkFrame");

        rig.Clicks.Open(IslandActivity.MediaPlaying);
        Assert.True(rig.Shell.Travel.IsTravelling);
        while (rig.Island.State == IslandVisualState.Expanding)
        {
            rig.Window.Advance(1.0 / 60);
            Assert.InRange(Find(rig, Picture).Filled, 0.85, 1);
        }

        Finish(rig, IslandVisualState.Expanded);
        Assert.Equal(1, frame.Opacity);
        var onCard = Find(rig, Picture).Box;

        rig.Island.ShowPages();
        Assert.True(rig.Shell.Travel.IsTravelling);
        var first = Find(rig, Picture).Box;
        Assert.InRange(Math.Abs(first.X - onCard.X) + Math.Abs(first.Y - onCard.Y) + Math.Abs(first.Width - onCard.Width), 0, 3); // no jump
        while (rig.Window.IsMoving)
        {
            Assert.InRange(Find(rig, Picture).Filled, 0.85, 1);
            Assert.Equal(1, rig.Shell.Children.OfType<EyesView>().Single().Opacity); // the eyes were there already
            rig.Window.Advance(1.0 / 60);
        }

        rig.Settle();
        Assert.False(rig.Shell.Travel.IsTravelling);
        Assert.Equal((1d, 1d), (frame.Opacity, Part(rig.Pages[(int)IslandPage.Media], "ArtworkFrame").Opacity));
        Assert.InRange(Find(rig, Picture).Box.Width, 71, 73);
    });

    [Fact]
    public void ACardClosedHalfWayOrTurnedAroundComesToRest() => RunOnSta(() =>
    {
        using var rig = new Rig(reduceMotion: false);
        Start(rig, IslandActivity.MediaPlaying);
        for (var steps = 2; steps < 30; steps += 4)
        {
            rig.Clicks.Open(IslandActivity.MediaPlaying);
            for (var i = 0; i < steps; i++)
                rig.Window.Advance(1.0 / 120);
            rig.Island.Toggle(); // closing
            rig.Window.Advance(1.0 / 120);
            rig.Island.Toggle(); // and open again: still the card
            Finish(rig, IslandVisualState.Expanded);
            Assert.NotNull(rig.Shell.ShownCard);
            rig.Island.ShowPages();
            for (var i = 0; i < steps; i++)
                rig.Window.Advance(1.0 / 120);
            rig.Island.Collapse();
            Finish(rig, IslandVisualState.Idle);
            Assert.Equal((rig.Island.IdleWidth, rig.Island.IdleHeight), (rig.PillBorder.ActualWidth, rig.PillBorder.ActualHeight));
            Assert.Equal(1, Part(rig.MediaView, "Thumbnail").Opacity);
        }
    });

    [Fact]
    public void TheCardKeepsItsHeightWhenTheNextTrackHasNoTimelineAndALongTitle() => RunOnSta(() =>
    {
        using var rig = new Rig();
        Start(rig, IslandActivity.MediaPlaying);
        rig.Clicks.Open(IslandActivity.MediaPlaying);
        Finish(rig, IslandVisualState.Expanded);
        var size = new Size(rig.PillBorder.ActualWidth, rig.PillBorder.ActualHeight);

        rig.Media.SetSessions([Song(Picture, new string('M', 400))]);
        Pump(() => ((TextBlock)Part(rig.Cards[IslandActivity.MediaPlaying], "TitleText")).Text.Length == 400);
        rig.Position.Apply();
        rig.Settle();

        Assert.Equal(size, new Size(rig.PillBorder.ActualWidth, rig.PillBorder.ActualHeight));
        Assert.True(Part(rig.Cards[IslandActivity.MediaPlaying], "TitleText").ActualWidth < 300);
    });

    [Fact]
    public void TheFocusCardShowsHowMuchHasPassed() => RunOnSta(() =>
    {
        using var rig = new Rig();
        Assert.Equal(0, rig.Focus.ElapsedPart);
        Start(rig, IslandActivity.FocusCountdown);
        Assert.InRange(rig.Focus.ElapsedPart, 0, 0.05);

        rig.Clicks.Open(IslandActivity.FocusCountdown);
        Finish(rig, IslandVisualState.Expanded);
        var bar = (ProgressBar)Part(rig.Cards[IslandActivity.FocusCountdown], "Elapsed");
        System.Windows.Data.BindingOperations.ClearBinding(bar, System.Windows.Controls.Primitives.RangeBase.ValueProperty);
        bar.Value = 0.5;
        rig.Settle();
        Assert.InRange(((FrameworkElement)bar.Template.FindName("PART_Indicator", bar)).ActualWidth / bar.ActualWidth, 0.49, 0.51);
    });

    /// <summary>Opt-in: pictures of the three cards in both styles, for a person to look at.</summary>
    [Fact]
    public void RendersTheCards()
    {
        var dir = System.Environment.GetEnvironmentVariable("LUNAR_RENDER_DIR");
        if (string.IsNullOrEmpty(dir))
            Assert.Skip("Renders PNGs for a person to look at; set LUNAR_RENDER_DIR to a folder to run it.");
        RunOnSta(() =>
        {
            foreach (var style in new[] { IslandStyle.Pill, IslandStyle.Notch })
            {
                foreach (var activity in new[] { IslandActivity.MediaPlaying, IslandActivity.FocusCountdown, IslandActivity.Recording })
                {
                    using var rig = new Rig();
                    rig.UseStyle(style);
                    Start(rig, activity);
                    rig.Clicks.Open(activity);
                    Finish(rig, IslandVisualState.Expanded);
                    var shot = new RenderTargetBitmap((int)rig.PillBorder.ActualWidth * 2, (int)rig.PillBorder.ActualHeight * 2, 192, 192, PixelFormats.Pbgra32);
                    var visual = new DrawingVisual();
                    using (var draw = visual.RenderOpen())
                    {
                        draw.DrawRectangle(Brushes.LightSteelBlue, null, new Rect(rig.PillBorder.RenderSize));
                        draw.DrawRectangle(new VisualBrush(rig.PillBorder), null, new Rect(rig.PillBorder.RenderSize));
                    }

                    shot.Render(visual);
                    var encoder = new PngBitmapEncoder();
                    encoder.Frames.Add(BitmapFrame.Create(shot));
                    using var file = File.Create(System.IO.Path.Combine(dir, $"card-{style}-{activity}.png".ToLowerInvariant()));
                    encoder.Save(file);
                }
            }
        });
    }
}
