using System.Globalization;
using Lunar.Windows.Media;
using Xunit;

namespace Lunar.Windows.IntegrationTests.Media;

// The reports of a real player are replayed as numbers only: the moment and the whole second it said.
public sealed class WholeSecondPositionsTests
{
    private static readonly DateTimeOffset Zero = new(2027, 1, 2, 1, 0, 0, TimeSpan.Zero);

    // Apple Music 1.1795 after "next": it counts ahead while the song loads, stands still, and then ticks every 1.027 s.
    // The step from 9 to 11 at 15.27 s proves that the song really began between 4.235 and 4.263 s.
    private const string AppleMusic =
        "3.182:0 3.333:0 4.222:0 4.279:1 4.323:1 4.789:1 4.835:1 5.312:1 6.044:2 7.062:2 8.090:3 9.117:4 10.139:5 11.167:6 12.195:7 13.211:8 14.235:9 " +
        "15.263:11 16.290:12 17.314:13 18.341:14 19.370:15 20.399:16 21.431:17 22.461:18 23.486:19 24.510:20 25.537:21 26.567:22 27.592:23 28.615:24";

    private static MediaSessionReading Report(double at, double position, GsmtcStatus status = GsmtcStatus.Playing, string title = "Song", double end = 226) => new(
        "player", "Player", title, "Artist", status, TimeSpan.Zero, TimeSpan.FromSeconds(end), TimeSpan.FromSeconds(position), Zero.AddSeconds(at), 1.0,
        true, true, true, true, false, true, []);

    private static double PositionAt(MediaSessionReading reading, double at) =>
        MediaSnapshotMapper.PositionOf(reading, TimeSpan.FromSeconds(1000), Zero.AddSeconds(at))!.Value.TotalSeconds;

    private static double Feed(WholeSecondPositions positions, double at, double position, GsmtcStatus status = GsmtcStatus.Playing, double? stamp = null) =>
        PositionAt(positions.Correct(Report(stamp ?? at, position, status), Zero.AddSeconds(at)), at);

    // A song that began at moment zero, reported every 1.027 s.
    private static (WholeSecondPositions Positions, double At) Playing(int ticks, double first = 20.9)
    {
        var positions = new WholeSecondPositions("player");
        var at = first;
        for (var i = 0; i < ticks; i++, at += 1.027)
            Feed(positions, at, Math.Floor(at));
        return (positions, at - 1.027);
    }

    [Fact]
    public void RealAppleMusicReports_AreWithinATenthOnceASecondWasSkipped_AndNeverLateByHalfASecond()
    {
        const double began = 4.25;
        var positions = new WholeSecondPositions("player");
        var before = new List<double>();
        foreach (var entry in AppleMusic.Split(' '))
        {
            var parts = entry.Split(':');
            var at = double.Parse(parts[0], CultureInfo.InvariantCulture);
            var said = double.Parse(parts[1], CultureInfo.InvariantCulture);
            var error = Feed(positions, at, said) - (at - began);
            if (at > 8.5)
            {
                before.Add(said - (at - began));
                Assert.InRange(error, -0.45, 0.35);
            }

            if (at > 15)
                Assert.InRange(error, -0.1, 0.1);
        }

        Assert.True(before.Min() < -0.9, "The player itself is up to a second behind.");
    }

    [Theory]
    [InlineData(0.02)]
    [InlineData(0.5)]
    [InlineData(0.97)]
    public void Position_ComesCloserWithEveryTick_AndThenStays(double phase)
    {
        var positions = new WholeSecondPositions("player");
        var worst = 0.0;
        for (var i = 0; i < 80; i++)
        {
            var at = 20 + phase + (i * 1.027);
            var error = Math.Abs(Feed(positions, at, Math.Floor(at)) - at);
            if (i >= 2)
                Assert.True(error < 0.7, $"tick {i}: {error}");
            if (i > 40)
                worst = Math.Max(worst, error);
        }

        Assert.True(worst < 0.06, worst.ToString(CultureInfo.InvariantCulture));
    }

    [Fact]
    public void APlayerThatReportsFractions_IsNeverTouched()
    {
        var positions = new WholeSecondPositions("player");
        foreach (var (at, position) in new[] { (1.0, 0.0), (1.5, 5.483), (4.9, 8.936), (9.0, 13.0), (10.0, 14.0), (11.0, 15.0), (12.0, 16.0) })
        {
            var report = Report(at, position);
            Assert.Same(report, positions.Correct(report, Zero.AddSeconds(at)));
        }
    }

    [Fact]
    public void OneReportOfAWholeSecond_IsTakenAsItIs()
    {
        var positions = new WholeSecondPositions("player");
        var first = Report(10, 60);
        Assert.Same(first, positions.Correct(first, Zero.AddSeconds(10)));
        Assert.Same(first, positions.Correct(first, Zero.AddSeconds(14)));
        var far = Report(20, 90); // the user moved it: no tick
        Assert.Same(far, positions.Correct(far, Zero.AddSeconds(20)));
    }

    [Fact]
    public void Pause_KeepsThePlace_AndResumeGoesOnFromIt()
    {
        var (positions, at) = Playing(60);
        var pause = at + 0.6;
        // First only the state changes; the report that belongs to it comes a moment later.
        Assert.InRange(Feed(positions, pause, Math.Floor(at), GsmtcStatus.Paused, stamp: at), pause - 0.06, pause + 0.06);
        Assert.InRange(Feed(positions, pause + 0.1, Math.Floor(pause), GsmtcStatus.Paused), pause - 0.06, pause + 0.06);

        var resume = pause + 30;
        Feed(positions, resume, Math.Ceiling(pause)); // rounded up by the player
        var later = resume + 1.0;
        Assert.InRange(Feed(positions, later, Math.Floor(pause + 1.0)), pause + 1.0 - 0.2, pause + 1.0 + 0.2);
    }

    [Fact]
    public void ASeekOrTheNextSong_IsFollowedAtOnce()
    {
        var (positions, at) = Playing(40);
        Assert.InRange(Feed(positions, at + 0.5, 120), 120, 121);

        var next = Report(at + 3, 0, title: "Another", end: 180);
        Assert.InRange(PositionAt(positions.Correct(next, Zero.AddSeconds(at + 3)), at + 3), 0, 1);
    }

    [Fact]
    public void AMoveWhilePaused_IsFollowed()
    {
        var (positions, at) = Playing(40);
        Feed(positions, at + 0.2, Math.Floor(at + 0.2), GsmtcStatus.Paused);
        Assert.InRange(Feed(positions, at + 5, 10, GsmtcStatus.Paused), 10, 10.999);
        Assert.InRange(Feed(positions, at + 8, 200, GsmtcStatus.Paused), 200, 200.999);
    }

    [Fact]
    public void AppleMusic_IsKnownFromTheFirstReport_AndItsClockIsPutForward()
    {
        var delay = WholeSecondPositions.AppleMusicDelay.TotalSeconds;
        var positions = new WholeSecondPositions("AppleInc.AppleMusicWin_nzyj5cx40ttqa!App");
        Assert.InRange(Feed(positions, 20.5, 20), 20 + delay, 21 + delay);
        for (var i = 1; i < 50; i++)
            Feed(positions, 20.5 + (i * 1.027), Math.Floor(20.5 + (i * 1.027)));
        var at = 20.5 + (50 * 1.027);
        Assert.InRange(Feed(positions, at, Math.Floor(at)), at + delay - 0.06, at + delay + 0.06);

        // A version that reports exactly needs no help.
        Assert.Equal(90.25, Feed(positions, at + 1, 90.25), 3);
        Assert.Equal(91, Feed(positions, at + 2, 91), 3);
    }

    [Fact]
    public void WithoutATimelineOrAStamp_NothingIsChanged()
    {
        var positions = new WholeSecondPositions("player");
        var live = Report(1, 5, end: 0);
        Assert.Same(live, positions.Correct(live, Zero));
        var unstamped = Report(1, 5) with { PositionStamp = null };
        Assert.Same(unstamped, positions.Correct(unstamped, Zero));
    }
}
