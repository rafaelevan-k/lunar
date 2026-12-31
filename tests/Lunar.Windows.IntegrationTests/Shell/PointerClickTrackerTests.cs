using Lunar.Application.Shell.Models;
using Lunar.Windows.Shell;
using Xunit;

namespace Lunar.Windows.IntegrationTests.Shell;

/// <summary>Raw Input reports into clicks (BE-53), without a mouse.</summary>
public sealed class PointerClickTrackerTests
{
    private const ushort LeftDown = 0x01, LeftUp = 0x02, RightDown = 0x04, RightUp = 0x08, MiddleDown = 0x10, MiddleUp = 0x20;
    private const ushort SideDown = 0x40, SideUp = 0x80, Wheel = 0x400;

    private readonly FakeSurroundings _surroundings = new();
    private readonly PointerClickTracker _tracker;
    private readonly List<PointerClick> _clicks = [];

    public PointerClickTrackerTests() => _tracker = new PointerClickTracker(_surroundings);

    private void Mouse(ushort buttons, int x, int y) => _tracker.Read(new RawMouseReport(0, buttons, 0, 0), new PixelPoint(x, y), _clicks.Add);

    [Theory]
    [InlineData(LeftDown, LeftUp)]
    [InlineData(RightDown, RightUp)]
    [InlineData(MiddleDown, MiddleUp)]
    public void APressAndItsReleaseMakeOneClick(int down, int up)
    {
        Mouse((ushort)down, -40, 500);
        Assert.Empty(_clicks);

        Mouse((ushort)up, -38, 501);

        Assert.Equal([new PointerClick(new PixelPoint(-40, 500), new PixelPoint(-38, 501), false, 4, 4)], _clicks);
    }

    [Fact]
    public void MovementTheWheelAndTheSideButtonsReportNothingAndAskWindowsNothing()
    {
        foreach (var buttons in new[] { (ushort)0, Wheel, SideDown, SideUp })
            Mouse(buttons, 10, 10);

        Assert.Empty(_clicks);
        Assert.Equal(0, _surroundings.Asked);
    }

    [Fact]
    public void AReleaseWhosePressCameBeforeTheWatcherStartedIsIgnored()
    {
        Mouse(LeftUp, 10, 10);
        Mouse(LeftDown, 20, 20);
        Mouse(LeftUp, 20, 20);
        Mouse(LeftUp, 30, 30);

        Assert.Equal(new PixelPoint(20, 20), Assert.Single(_clicks).Press);
    }

    [Fact]
    public void TwoButtonsHeldTogetherAreKeptApart()
    {
        Mouse(LeftDown, 10, 10);
        Mouse(RightDown, 200, 200);
        Mouse(LeftUp, 200, 200);
        Mouse(RightUp, 200, 200);

        Assert.Equal([true, false], _clicks.Select(c => c.IsDrag));
    }

    [Fact]
    public void APressAndReleaseInOneReportAreAClick()
    {
        Mouse(LeftDown | LeftUp, 50, 60);

        Assert.Equal(new PixelPoint(50, 60), Assert.Single(_clicks).Release);
    }

    [Fact]
    public void ALunarWindowThatClosesOnThePressStillCounts()
    {
        _surroundings.Own = true; // for example a menu that is gone by the time of the release
        Mouse(LeftDown, 50, 60);
        _surroundings.Own = false;
        Mouse(LeftUp, 50, 60);

        Assert.True(Assert.Single(_clicks).OnLunarWindow);
    }

    [Fact]
    public void ALunarWindowUnderTheReleaseCounts()
    {
        Mouse(LeftDown, 50, 60);
        _surroundings.Own = true;
        Mouse(LeftUp, 50, 60);

        Assert.True(Assert.Single(_clicks).OnLunarWindow);
    }

    [Fact]
    public void TheDragThresholdIsAskedWhereThePressWas()
    {
        _surroundings.Threshold = p => p.X < 0 ? (8, 6) : (4, 4);
        Mouse(LeftDown, -5, 0);
        Mouse(LeftUp, 5, 0);

        Assert.Equal((8, 6), (_clicks[0].DragThresholdX, _clicks[0].DragThresholdY));
    }

    [Fact]
    public void ATapUsesItsOwnPositionBecauseTheCursorIsStillElsewhereAtThePress()
    {
        // The values the BE-53 proof recorded for a tap at 300,480 on a 1920×1080 desktop.
        var stale = new PixelPoint(1500, 900);
        _tracker.Read(new RawMouseReport(PointerClickTracker.MoveAbsolute | PointerClickTracker.VirtualDesktop, LeftDown, 10240, 29127), stale, _clicks.Add);
        _tracker.Read(new RawMouseReport(PointerClickTracker.MoveAbsolute | PointerClickTracker.VirtualDesktop, LeftUp, 10240, 29127), new PixelPoint(300, 480), _clicks.Add);

        var tap = Assert.Single(_clicks);
        Assert.Equal((new PixelPoint(300, 480), new PixelPoint(300, 480), false), (tap.Press, tap.Release, tap.IsDrag));
    }

    [Theory]
    [InlineData(true, 0, -1920)]
    [InlineData(true, 65535, 1920)]
    [InlineData(true, 32768, 0)]
    [InlineData(false, 0, 0)]
    [InlineData(false, 65535, 1920)]
    public void AnAbsolutePositionSpansThePrimaryDisplayOrTheWholeDesktop(bool wholeDesktop, int raw, int x)
    {
        _surroundings.Desktop = new PixelRect(-1920, 0, 3840, 1080);
        var flags = (ushort)(PointerClickTracker.MoveAbsolute | (wholeDesktop ? PointerClickTracker.VirtualDesktop : 0));

        _tracker.Read(new RawMouseReport(flags, LeftDown | LeftUp, raw, 0), new PixelPoint(77, 77), _clicks.Add);

        Assert.Equal(new PixelPoint(x, 0), _clicks[0].Press);
    }

    private sealed class FakeSurroundings : IPointerSurroundings
    {
        public bool Own { get; set; }

        public int Asked { get; private set; }

        public PixelRect Desktop { get; set; } = new(0, 0, 1920, 1080);

        public Func<PixelPoint, (int X, int Y)> Threshold { get; set; } = _ => (4, 4);

        public PixelRect Screen(bool wholeDesktop)
        {
            Asked++;
            return wholeDesktop ? Desktop : new PixelRect(0, 0, 1920, 1080);
        }

        public bool IsOwnWindow(PixelPoint point)
        {
            Asked++;
            return Own;
        }

        public (int X, int Y) DragThreshold(PixelPoint point)
        {
            Asked++;
            return Threshold(point);
        }
    }
}
