using System.Runtime.InteropServices;
using Lunar.Application.Abstractions.Shell;
using Lunar.Application.Shell.Models;
using Lunar.Domain.Shared;
using Lunar.Windows.Environment;
using Lunar.Windows.Shell;
using Xunit;

namespace Lunar.Windows.IntegrationTests.Shell;

/// <summary>BE-82: a strip at either edge, as Windows gives it.</summary>
public sealed class WindowsScreenStripTests
{
    [Fact]
    public void WithoutAWindowThereIsNoStrip()
    {
        using var strip = new WindowsScreenStrip();
        Assert.Equal(ErrorCode.InvalidInput, strip.Reserve(0, DisplayInfo.Fallback, StripEdge.Upper, 10).Error!.Code);
        strip.Release(); // harmless
    }

    // Moves the maximized windows of this PC for a moment: LUNAR_REAL_TASKBAR=1.
    [Theory]
    [InlineData(StripEdge.Upper)]
    [InlineData(StripEdge.Lower)]
    public async Task WindowsMakesRoomAndTakesItBack(StripEdge edge)
    {
        if (global::System.Environment.GetEnvironmentVariable("LUNAR_REAL_TASKBAR") != "1")
            Assert.Skip("Changes the work area of this PC for a moment; set LUNAR_REAL_TASKBAR=1.");
        using var displays = new MonitorInfoProvider();
        DisplayInfo Main() => displays.GetDisplays().Value.First(d => d.IsPrimary);
        var before = Main();
        var window = CreateWindowEx(0, "STATIC", "", 0, 0, 0, 10, 10, 0, 0, 0, 0);
        try
        {
            using var strip = new WindowsScreenStrip();
            Assert.True(strip.Reserve(window, before, edge, 60).IsSuccess);
            await Until(() => Main().WorkArea != before.WorkArea);
            var during = Main().WorkArea;
            Assert.Equal(edge == StripEdge.Upper ? (before.WorkArea.Y + 60, before.WorkArea.Bottom) : (before.WorkArea.Y, before.WorkArea.Bottom - 60), (during.Y, during.Bottom));
            strip.Release();
            await Until(() => Main().WorkArea == before.WorkArea);
        }
        finally
        {
            DestroyWindow(window);
        }
    }

    private static async Task Until(Func<bool> done)
    {
        for (var i = 0; !done() && i < 60; i++)
            await Task.Delay(50, TestContext.Current.CancellationToken);
        Assert.True(done());
    }

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern nint CreateWindowEx(int exStyle, string windowClass, string name, int style, int x, int y, int width, int height, nint parent, nint menu, nint instance, nint data);

    [DllImport("user32.dll")]
    private static extern bool DestroyWindow(nint window);
}
