using Lunar.Application.Shell;
using Lunar.Application.Shell.Models;
using Xunit;

namespace Lunar.Application.Tests.Shell;

// BE-59 (ADR-0041): the order of the pages and the hidden ones, always usable.
public sealed class PageLayoutTests
{
    private static readonly IslandPage[] Default = Enum.GetValues<IslandPage>();

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData(" , ,")]
    [InlineData("System,Media,Pomodoro,Converter,Notes,Usage")]
    [InlineData("3,1,Films")]
    public void TheDefaultOrderIsStoredAsNothing(string? order)
    {
        var layout = PageLayout.Parse(order, null);
        Assert.Equal(Default, layout.All);
        Assert.Equal(Default, layout.Visible);
        Assert.Null(layout.Order);
        Assert.Null(layout.Hidden);
    }

    [Fact]
    public void MissingPagesComeLastAndRepeatedOnesOnce()
    {
        var layout = PageLayout.Parse("notes, Media,Notes", "usage,Usage");
        Assert.Equal([IslandPage.Notes, IslandPage.Media, IslandPage.System, IslandPage.Pomodoro, IslandPage.Converter, IslandPage.Usage], layout.All);
        Assert.Equal("Usage", layout.Hidden);
        Assert.DoesNotContain(IslandPage.Usage, layout.Visible);
        var again = PageLayout.Parse(layout.Order, layout.Hidden);
        Assert.Equal(layout.All, again.All);
        Assert.Equal(layout.Visible, again.Visible);
    }

    [Fact]
    public void APageMovesOnePlaceAndStopsAtTheEnds()
    {
        var layout = PageLayout.Parse(null, null);
        Assert.Same(layout, layout.Move(IslandPage.System, -1));
        Assert.Same(layout, layout.Move(IslandPage.Usage, 1));
        var moved = layout.Move(IslandPage.Media, -1);
        Assert.Equal("Media,System,Pomodoro,Converter,Notes,Usage", moved.Order);
        Assert.Null(moved.Move(IslandPage.Media, 1).Order);
    }

    [Fact]
    public void TheLastVisiblePageStays()
    {
        var layout = PageLayout.Parse(null, null);
        foreach (var page in Default[1..])
            layout = layout.Show(page, false);
        Assert.Equal([IslandPage.System], layout.Visible);
        Assert.Same(layout, layout.Show(IslandPage.System, false));
        Assert.Equal([IslandPage.System, IslandPage.Notes], layout.Show(IslandPage.Notes, true).Visible);
        Assert.Equal(Default, PageLayout.Parse(null, string.Join(',', Default)).Visible); // all hidden: none is
    }
}
