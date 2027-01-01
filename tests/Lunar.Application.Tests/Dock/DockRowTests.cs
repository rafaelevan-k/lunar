using Lunar.Application.Dock;
using Xunit;

namespace Lunar.Application.Tests.Dock;

public sealed class DockRowTests
{
    private static AppWindow Window(long id, string app, bool active = false) => new(id, app, "title", false, active);

    private static string Show(IEnumerable<DockApp> row) => string.Join(' ', row.Select(app => $"{app.Key}{(app.IsPinned ? "*" : "")}{app.Windows.Count}"));

    [Fact]
    public void PinnedAppsComeFirstInTheUsersOrderAndOpenOnesFollow()
    {
        var row = DockRow.Build(DockPins.Parse("b|a"), [Window(1, "c"), Window(2, "A"), Window(3, "a")], []);
        Assert.Equal("b*0 a*2 c1", Show(row));
    }

    [Fact]
    public void AnOpenAppKeepsItsPlaceWhenAnotherComesToTheFront()
    {
        var first = DockRow.Build(DockPins.None, [Window(1, "a"), Window(2, "b")], []);
        var later = DockRow.Build(DockPins.None, [Window(3, "c"), Window(2, "b"), Window(1, "a")], first);
        Assert.Equal("a1 b1 c1", Show(later));
        Assert.Equal("a1 c1", Show(DockRow.Build(DockPins.None, [Window(3, "c"), Window(1, "a")], later)));
    }

    [Fact]
    public void AnUnpinnedAppStaysOnlyWhileItIsOpen()
    {
        AppWindow[] windows = [Window(1, "a"), Window(2, "b")];
        var pinned = DockRow.Build(DockPins.Parse("a|x"), windows, []);
        Assert.Equal("b1 a1", Show(DockRow.Build(DockPins.None, windows, pinned)));
    }

    [Theory]
    [InlineData(0, false, DockClick.Open)]
    [InlineData(1, false, DockClick.BringForward)]
    [InlineData(1, true, DockClick.Minimize)]
    [InlineData(2, true, DockClick.Choose)]
    public void AClickDependsOnTheWindows(int count, bool active, DockClick expected) =>
        Assert.Equal(expected, DockRow.ClickOn(new DockApp("a", true, [.. Enumerable.Range(1, count).Select(i => Window(i, "a", active && i == 1))])));
}
