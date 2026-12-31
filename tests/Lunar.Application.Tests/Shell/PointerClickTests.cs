using Lunar.Application.Shell.Models;
using Xunit;

namespace Lunar.Application.Tests.Shell;

/// <summary>Which clicks close the open island (ADR-0030, BE-53).</summary>
public sealed class PointerClickTests
{
    private static readonly PixelRect Island = new(700, 8, 520, 320);

    private static PointerClick Click(int pressX, int pressY, int releaseX, int releaseY, bool own = false, int threshold = 4) =>
        new(new PixelPoint(pressX, pressY), new PixelPoint(releaseX, releaseY), own, threshold, threshold);

    [Theory]
    [InlineData(0, 0, false)]
    [InlineData(3, 0, false)]
    [InlineData(4, 4, false)] // at the threshold Windows still calls it a click
    [InlineData(-4, -4, false)]
    [InlineData(5, 0, true)]
    [InlineData(0, 5, true)]
    [InlineData(-5, 0, true)]
    [InlineData(0, -5, true)]
    public void AMovementOverTheWindowsThresholdIsADrag(int dx, int dy, bool drag)
    {
        var click = Click(100, 600, 100 + dx, 600 + dy);

        Assert.Equal(drag, click.IsDrag);
        Assert.Equal(!drag, click.IsOutside(Island));
    }

    [Theory]
    [InlineData(4, 6, true)] // 100 %
    [InlineData(6, 6, false)] // 150 %: the same movement is still a click
    [InlineData(8, 8, false)] // 200 %
    [InlineData(8, 9, true)]
    public void TheThresholdOfTheDisplayUnderThePressCounts(int threshold, int moved, bool drag) =>
        Assert.Equal(drag, Click(-1500, 300, -1500 + moved, 300, threshold: threshold).IsDrag);

    [Fact]
    public void TheTwoDirectionsHaveTheirOwnThreshold()
    {
        var click = new PointerClick(new PixelPoint(0, 0), new PixelPoint(6, 2), false, 6, 2);

        Assert.False(click.IsDrag);
        Assert.True((click with { Release = new PixelPoint(2, 6) }).IsDrag);
    }

    [Theory]
    [InlineData(100, 600, true)]
    [InlineData(699, 100, true)] // one pixel left of the outline
    [InlineData(700, 100, false)] // on it
    [InlineData(1219, 327, false)] // the last pixel inside
    [InlineData(1220, 327, true)]
    [InlineData(1219, 328, true)]
    [InlineData(900, 7, true)]
    [InlineData(-800, -200, true)] // a display left of and above the primary
    public void OnlyAClickOutsideTheOutlineCounts(int x, int y, bool outside) =>
        Assert.Equal(outside, Click(x, y, x, y).IsOutside(Island));

    [Theory]
    [InlineData(699, 100, 701, 100)] // in
    [InlineData(701, 100, 699, 100)] // out
    public void AClickAcrossTheOutlineIsNotOutside(int pressX, int pressY, int releaseX, int releaseY)
    {
        var click = Click(pressX, pressY, releaseX, releaseY);

        Assert.False(click.IsDrag);
        Assert.False(click.IsOutside(Island));
    }

    [Fact]
    public void AFileDraggedFromExplorerToTheIslandIsNotAnOutsideClick() =>
        Assert.False(Click(100, 600, 900, 200).IsOutside(Island));

    [Fact]
    public void AClickOnAnotherLunarWindowIsNotAnOutsideClick() =>
        Assert.False(Click(100, 600, 100, 600, own: true).IsOutside(Island));

    [Fact]
    public void ExtremePositionsDoNotOverflow() =>
        Assert.True(Click(int.MinValue, int.MinValue, int.MaxValue, int.MaxValue).IsDrag);
}
