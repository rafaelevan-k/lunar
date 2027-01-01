using Lunar.Windows.Shell;
using Xunit;

namespace Lunar.Windows.IntegrationTests.Shell;

public sealed class WindowsWindowFrameTests
{
    [Theory]
    [InlineData(0x17181C, 0x1C1817)]
    [InlineData(0xFF0000, 0x0000FF)]
    [InlineData(0x000001, 0x010000)]
    public void AColourIsTurnedRoundForWindows(int rgb, int colorRef) => Assert.Equal(colorRef, WindowsWindowFrame.ToColorRef(rgb));

    [Theory]
    [InlineData(0)]
    [InlineData(0x7FFFFFF1)]
    public void AWindowThatIsNotThereIsNoError(int handle) => new WindowsWindowFrame().Paint(handle, true, 0x17181C);
}
