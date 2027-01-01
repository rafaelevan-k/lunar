using System.Collections.Concurrent;
using Lunar.Application.Abstractions.Shell;
using Lunar.Application.Shell.Models;
using Lunar.Windows.Capture;
using Xunit;

namespace Lunar.Windows.IntegrationTests.Capture;

/// <summary>FE-71: what is behind the glass is read only while it is wanted, and only another picture is handed on.</summary>
public sealed class ScreenBackdropTests
{
    private readonly ConcurrentQueue<BackdropPicture> _seen = new();
    private readonly Screen _screen = new();

    private BackdropWatch Watch() => new(_seen.Enqueue, area => _screen.Open(area), null);

    [Fact]
    public async Task APictureComesAtOnceAndThenOnlyWhenItChanged()
    {
        using var watch = Watch();
        watch.Look(new PixelRect(10, 20, 40, 20), 2);
        await Until(() => !_seen.IsEmpty);
        await Task.Delay(400, TestContext.Current.CancellationToken);
        var first = Assert.Single(_seen);
        Assert.Equal((new PixelRect(10, 20, 40, 20), 20, 10, 200), (first.Area, first.Width, first.Height, first.Pixels.Length));

        _screen.Colour = 0x112233;
        await Until(() => _seen.Count == 2);
        Assert.Equal(0x112233, _seen.Last().Pixels[55]);
    }

    [Fact]
    public async Task ItLooksOftenOnlyWhileSomethingMoves()
    {
        using var watch = Watch();
        watch.Look(new PixelRect(0, 0, 40, 20), 2);
        await Until(() => !_seen.IsEmpty);
        await Task.Delay(1000, TestContext.Current.CancellationToken);
        var before = watch.Looks;
        await Task.Delay(1000, TestContext.Current.CancellationToken);
        Assert.InRange(watch.Looks - before, 1, 11); // 8 a second
    }

    [Fact]
    public async Task PausedOrDisposedItReadsNothingAndHoldsNothing()
    {
        var watch = Watch();
        watch.Look(new PixelRect(0, 0, 40, 20), 2);
        await Until(() => !_seen.IsEmpty);
        watch.Pause();
        await Until(() => _screen.Opened == 0);
        var looks = watch.Looks;
        await Task.Delay(300, TestContext.Current.CancellationToken);
        Assert.Equal(looks, watch.Looks);

        watch.Look(new PixelRect(0, 0, 60, 20), 2);
        await Until(() => _seen.Last().Area.Width == 60);
        watch.Dispose();
        await Until(() => _screen.Opened == 0);
        watch.Look(new PixelRect(0, 0, 40, 20), 2); // harmless
        watch.Dispose();
    }

    [Fact]
    public async Task AScreenThatCannotBeReadNowIsTriedAgain()
    {
        _screen.Refuses = true;
        using var watch = Watch();
        watch.Look(new PixelRect(0, 0, 40, 20), 2);
        await Task.Delay(300, TestContext.Current.CancellationToken);
        Assert.Empty(_seen);
        _screen.Refuses = false;
        await Until(() => !_seen.IsEmpty);
    }

    [Fact]
    public void SofteningKeepsAPlainColourAndSpreadsAnEdge()
    {
        var plain = Enumerable.Repeat(0x406080, 200).ToArray();
        Soften.Blur(plain, new int[200], 20, 10, 3);
        Assert.All(plain, c => Assert.Equal(0x406080, c));

        var edge = Enumerable.Range(0, 200).Select(i => i % 20 < 10 ? 0 : 0xFFFFFF).ToArray();
        Soften.Blur(edge, new int[200], 20, 10, 3);
        var row = edge.Take(20).Select(c => c & 255).ToArray();
        Assert.Equal(row.Order(), row);
        Assert.InRange(row[9], 60, 127);
        Assert.Equal((0, 255), (row[0], row[19]));
    }

    private static async Task Until(Func<bool> done)
    {
        for (var i = 0; i < 1000 && !done(); i++)
            await Task.Delay(5, TestContext.Current.CancellationToken);
        Assert.True(done());
    }

    private sealed class Screen
    {
        private int _open;

        public volatile int Colour = 0x808080;
        public volatile bool Refuses;

        public int Opened => Volatile.Read(ref _open);

        public IScreenCopy Open(PixelRect area)
        {
            _ = area;
            Interlocked.Increment(ref _open);
            return new OneCopy(this);
        }

        private sealed class OneCopy(Screen screen) : IScreenCopy
        {
            public bool Copy(int[] pixels)
            {
                Array.Fill(pixels, screen.Colour);
                return !screen.Refuses;
            }

            public void Dispose() => Interlocked.Decrement(ref screen._open);
        }
    }
}
