using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Lunar.Application.Settings.Models;
using Lunar.Desktop.Features.Eyes;
using Lunar.Desktop.Shell;
using Lunar.Desktop.UITests.Features;
using Xunit;
using static Lunar.Desktop.UITests.Shell.IslandLookTests;

namespace Lunar.Desktop.UITests.Shell;

// FE-53 (ADR-0043): the eyes always, while closed or never.
public sealed class EyesVisibilityTests
{
    private static EyesView EyesOf(Rig rig) => rig.Shell.Children.OfType<EyesView>().Single();

    public static TheoryData<IslandStyle, EyesVisibility, string, string> Choices()
    {
        var data = new TheoryData<IslandStyle, EyesVisibility, string, string>();
        foreach (var style in Enum.GetValues<IslandStyle>())
        {
            data.Add(style, EyesVisibility.WhileClosed, "Eyes", "Line");
            data.Add(style, EyesVisibility.Always, "Eyes", "Eyes");
            data.Add(style, EyesVisibility.Never, "Nothing", "Line");
        }

        return data;
    }

    [Theory]
    [MemberData(nameof(Choices))]
    public void EachChoiceShowsTheEyesWhereItSaysAndTheStripStillWorks(IslandStyle style, EyesVisibility choice, string closed, string open) => RunOnSta(() =>
    {
        using var rig = new Rig();
        rig.UseStyle(style);
        rig.Shell.SetEyes(choice);
        rig.Settle();
        var eyes = EyesOf(rig);
        eyes.ClickCommand = rig.Island.ToggleCommand;
        AssertShown(eyes, closed);

        Click(rig, eyes, IslandVisualState.Expanded);
        AssertShown(eyes, open);

        Click(rig, eyes, IslandVisualState.Idle); // the strip closes the open island, whatever it shows
        AssertShown(eyes, closed);
    });

    private static void Click(Rig rig, EyesView eyes, IslandVisualState until)
    {
        var middle = new Point(eyes.ActualWidth / 2, eyes.ActualHeight / 2);
        var place = eyes.TransformToAncestor(rig.Shell).Transform(middle);
        var hit = rig.Shell.InputHitTest(place) as DependencyObject;
        while (hit is not null and not EyesView)
            hit = VisualTreeHelper.GetParent(hit);
        Assert.Same(eyes, hit); // a real click in the middle reaches the strip
        eyes.PointerPressed();
        eyes.PointerReleased(middle);
        Pump(() => rig.Island.State == until);
        rig.Settle();
    }

    private static void AssertShown(EyesView eyes, string what)
    {
        Assert.Equal(what, eyes.Shown.ToString());
        Assert.Equal(what == "Eyes", ((FrameworkElement)eyes.FindName("Art")).IsVisible);
        Assert.Equal(what == "Line", ((FrameworkElement)eyes.FindName("Handle")).IsVisible);
    }

    [Fact]
    public void AChangeAppliesAtOnceAndEyesThatAreNotShownStandStill() => RunOnSta(() =>
    {
        using var rig = new Rig();
        var eyes = EyesOf(rig);
        var timer = new MediaPillTests.FakeTimer();
        using var controller = new EyeAnimationController(timer, SystemRandomSource.Instance, TimeProvider.System);
        controller.Start();
        eyes.Attach(controller);
        Assert.NotNull(timer.Pending); // the next blink is planned

        rig.Shell.SetEyes(EyesVisibility.Never);
        Assert.Equal(EyesArt.Nothing, eyes.Shown);
        Assert.Null(timer.Pending);

        rig.Shell.SetEyes(EyesVisibility.WhileClosed);
        Assert.Equal(EyesArt.Eyes, eyes.Shown);
        Assert.NotNull(timer.Pending);

        rig.Open(true);
        Assert.Equal(EyesArt.Line, eyes.Shown);
        Assert.Null(timer.Pending);
    });

    [Fact]
    public void AnActivityStillTakesThePlaceOfAPlainIsland() => RunOnSta(() =>
    {
        using var rig = new Rig();
        rig.Shell.SetEyes(EyesVisibility.Never);
        rig.RunFocus(true);
        Assert.Equal(IslandActivity.FocusCountdown, rig.Activity.Current);
        Assert.False(EyesOf(rig).IsVisible);
        rig.RunFocus(false);
        Assert.True(EyesOf(rig).IsVisible); // the empty strip that takes the click
        Assert.Equal(EyesArt.Nothing, EyesOf(rig).Shown);
    });
}
