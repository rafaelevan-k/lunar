using System.Diagnostics;
using Lunar.Windows.Environment;
using Xunit;

namespace Lunar.Windows.IntegrationTests.Environment;

public sealed class WindowsMemoryReleaseTests
{
    [Fact]
    public void WhatIsNotInUseGoesBackToWindowsAndNothingIsLost() // FE-79
    {
        var block = new byte[96 * 1024 * 1024];
        for (var i = 0; i < block.Length; i += 4096)
            block[i] = (byte)(i / 4096);
        using var self = Process.GetCurrentProcess();
        var before = self.WorkingSet64;

        new WindowsMemoryRelease().Release();
        self.Refresh();

        Assert.True(before - self.WorkingSet64 > 64 * 1024 * 1024, $"{before} before, {self.WorkingSet64} after");
        for (var i = 0; i < block.Length; i += 4096)
            Assert.Equal((byte)(i / 4096), block[i]);
    }
}
