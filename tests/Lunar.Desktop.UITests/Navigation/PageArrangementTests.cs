using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using Lunar.Application.Shell;
using Lunar.Desktop.Navigation;
using Lunar.Desktop.Shell;
using Lunar.Desktop.UITests.Shell;
using Xunit;
using static Lunar.Desktop.UITests.Shell.IslandLookTests;

namespace Lunar.Desktop.UITests.Navigation;

// FE-54 (ADR-0041): the pages in the user's order, without the hidden ones.
public sealed class PageArrangementTests
{
    private static PageNavigationViewModel Model() => new(["S", "M", "P", "C", "N", "U"]);

    [Fact]
    public void TheOrderTheEndsAndTheTitlesFollow()
    {
        var model = Model();
        var raised = new List<string?>();
        model.PropertyChanged += (_, e) => raised.Add(e.PropertyName);
        model.GoTo(IslandPage.Pomodoro);
        raised.Clear();

        Assert.True(model.Arrange(PageLayout.Parse("Notes,Pomodoro,Media", "System,Usage")));

        Assert.Equal(["N", "P", "M", "C"], model.Titles);
        Assert.Equal(4, model.Count);
        Assert.Equal((1, IslandPage.Pomodoro, "P"), (model.SelectedIndex, model.SelectedPage, model.SelectedTitle));
        Assert.Contains(nameof(model.SelectedIndex), raised);
        Assert.False(model.GoTo(IslandPage.System)); // hidden
        Assert.False(model.GoTo(4));
        Assert.True(model.GoTo(IslandPage.Converter));
        Assert.False(model.CanGoNext);
        Assert.False(model.Arrange(PageLayout.Parse("Notes,Pomodoro,Media", "System,Usage"))); // the same
    }

    [Theory]
    [InlineData(IslandPage.Media, "Media", IslandPage.Pomodoro)] // the next one
    [InlineData(IslandPage.Usage, "Usage", IslandPage.Notes)] // the last one: the one before it
    [InlineData(IslandPage.Notes, "Notes,Usage", IslandPage.Converter)]
    public void AHiddenSelectedPageGivesItsPlaceToTheNearest(IslandPage selected, string hidden, IslandPage expected)
    {
        var model = Model();
        model.GoTo(selected);
        model.Arrange(PageLayout.Parse(null, hidden));
        Assert.Equal(expected, model.SelectedPage);
    }

    [Theory]
    [InlineData(Lunar.Application.Settings.Models.IslandStyle.Pill)]
    [InlineData(Lunar.Application.Settings.Models.IslandStyle.Notch)]
    public void TheIslandShowsThemWithTheirDotsAndTabs(Lunar.Application.Settings.Models.IslandStyle style) => RunOnSta(() =>
    {
        using var rig = new Rig();
        rig.UseStyle(style);
        rig.Navigation.GoTo(IslandPage.Converter);
        rig.Navigation.Arrange(PageLayout.Parse("Usage,Converter,System", "Notes"));
        rig.Open(true);

        var swiper = rig.Shell.Swiper;
        Assert.Same(rig.Pages[(int)IslandPage.Converter], swiper.CurrentPage);
        Assert.Equal(1, swiper.SelectedIndex);
        foreach (var name in new[] { "Dots", "Tabs" })
        {
            var buttons = ((Panel)swiper.FindName(name)).Children.OfType<RadioButton>().ToList();
            Assert.Equal(5, buttons.Count);
            Assert.Equal([false, true, false, false, false], buttons.Select(b => b.IsChecked == true));
            Assert.Contains("Usage", AutomationProperties.GetName(buttons[0]), StringComparison.Ordinal);
            Assert.DoesNotContain(buttons, b => AutomationProperties.GetName(b).Contains("Notes", StringComparison.Ordinal));
        }

        // The selected page is really the one in view.
        var page = (FrameworkElement)rig.Pages[(int)IslandPage.Converter];
        var viewport = (FrameworkElement)swiper.FindName("Viewport");
        Assert.Equal(0, page.TranslatePoint(new Point(), viewport).X, 0.5);

        ((Panel)swiper.FindName("Tabs")).Children.OfType<RadioButton>().First().IsChecked = true;
        Assert.Equal(IslandPage.Usage, rig.Navigation.SelectedPage);
        Assert.False(rig.Navigation.Previous());

        // Back to all six, while it is open.
        rig.Navigation.Arrange(PageLayout.Parse(null, null));
        rig.Settle();
        Assert.Equal(6, ((Panel)swiper.FindName("Dots")).Children.Count);
        Assert.Same(rig.Pages[(int)IslandPage.Usage], swiper.CurrentPage);
    });

    [Fact]
    public void AnActivityOfAHiddenPageStillHasItsPillAndCard() => RunOnSta(() =>
    {
        using var rig = new Rig();
        rig.Navigation.Arrange(PageLayout.Parse(null, "Pomodoro"));
        rig.RunFocus(true);
        Assert.Equal(IslandActivity.FocusCountdown, rig.Activity.Current);

        rig.Clicks.Open(IslandActivity.FocusCountdown);
        Pump(() => rig.Island.State == IslandVisualState.Expanded);
        Assert.Same(rig.Cards[IslandActivity.FocusCountdown], rig.Shell.ShownCard);

        Assert.True(rig.Island.ShowPages());
        rig.Settle();
        Assert.Equal(IslandPage.System, rig.Navigation.SelectedPage); // the page used last
    });
}
