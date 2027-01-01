using System.Windows;
using System.Windows.Controls;
using Lunar.Desktop.Controls;
using Xunit;
using Look = Lunar.Desktop.UITests.Shell.IslandLookTests;

namespace Lunar.Desktop.UITests.Controls;

// FE-67: how a row makes room, and the lines of a group.
public sealed class SettingRowTests
{
    private static (SettingRowPanel Panel, FrameworkElement Words, FrameworkElement Control) Row(double words, double control, double width)
    {
        var panel = new SettingRowPanel();
        var first = new WrapPanel();
        for (var i = 0; i < words / 50; i++)
            first.Children.Add(new Border { Width = 50, Height = 20 });
        var second = new Border { Width = control, Height = 30 };
        panel.Children.Add(first);
        panel.Children.Add(second);
        panel.Measure(new Size(width, double.PositiveInfinity));
        panel.Arrange(new Rect(0, 0, width, panel.DesiredSize.Height));
        return (panel, first, second);
    }

    [Fact]
    public void WithRoomTheControlIsOnTheRightAndTheWordsWrapBesideIt() => Look.RunOnSta(() =>
    {
        var (panel, words, control) = Row(words: 600, control: 44, width: 400);
        Assert.False(panel.IsStacked);
        Assert.Equal(356, control.TranslatePoint(default, panel).X);
        Assert.True(words.ActualWidth <= 336);
        Assert.Equal(40, words.ActualHeight);
        Assert.Equal(40, panel.ActualHeight);
        Assert.Equal(5, control.TranslatePoint(default, panel).Y); // in the middle
    });

    [Fact]
    public void WithoutRoomTheControlGoesBelow() => Look.RunOnSta(() =>
    {
        var (panel, words, control) = Row(words: 200, control: 260, width: 300);
        Assert.True(panel.IsStacked);
        Assert.Equal(new Point(0, 28), control.TranslatePoint(default, panel));
        Assert.Equal(20, words.ActualHeight);
    });

    [Fact]
    public void AShortNameDoesNotNeedMuchRoom() => Look.RunOnSta(() => Assert.False(Row(words: 50, control: 220, width: 300).Panel.IsStacked));

    [Fact]
    public void AGroupDrawsALineOnlyBetweenTheRowsThatAreShown() => Look.RunOnSta(() =>
    {
        var group = new SettingGroup();
        foreach (var hidden in new[] { true, false, true, false, false, true })
            group.Children.Add(new Border { Height = 20, Visibility = hidden ? Visibility.Collapsed : Visibility.Visible });
        group.Measure(new Size(100, 1000));
        group.Arrange(new Rect(group.DesiredSize));
        Assert.Equal([20, 41], group.Lines);
        Assert.Equal(62, group.DesiredSize.Height);
    });
}
