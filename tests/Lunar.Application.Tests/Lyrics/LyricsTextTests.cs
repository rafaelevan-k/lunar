using Lunar.Application.Lyrics;
using Xunit;

namespace Lunar.Application.Tests.Lyrics;

// ADR-0046: the pure parts. Every lyric here is invented.
public sealed class LyricsTextTests
{
    private static TimeSpan Ms(int milliseconds) => TimeSpan.FromMilliseconds((double)milliseconds);

    private static SongLyrics Parse(string text) => LrcParser.Parse(text) ?? throw new InvalidOperationException("Nothing was parsed.");

    // ---- parser ----------------------------------------------------------------------------------------------------------

    [Fact]
    public void TimedLinesAreReadAndSorted()
    {
        var song = Parse("[ti:Example]\r\n[ar:Nobody]\r\n[00:10.50]Second line\r\n[00:02.00] First line \r\n[01:02]Third line");

        Assert.True(song.IsTimed);
        Assert.Equal([new LyricLine(Ms(2000), "First line"), new LyricLine(Ms(10_500), "Second line"), new LyricLine(Ms(62_000), "Third line")], song.Lines);
    }

    [Theory]
    [InlineData("[0:01]a", 1000)]
    [InlineData("[00:01.5]a", 1500)]
    [InlineData("[00:01.25]a", 1250)]
    [InlineData("[00:01.125]a", 1125)]
    [InlineData("[00:01:25]a", 1250)]
    [InlineData("[100:00.00]a", 6_000_000)]
    public void EveryCommonStampIsUnderstood(string line, int milliseconds) =>
        Assert.Equal(Ms(milliseconds), Assert.Single(Parse(line).Lines).At);

    [Fact]
    public void ALineWithSeveralTimesIsSungAtEachOfThem()
    {
        var song = Parse("[00:05.00][00:20.00]Chorus words\n[00:10.00]Verse words");

        Assert.Equal(["Chorus words", "Verse words", "Chorus words"], song.Lines.Select(l => l.Text));
        Assert.Equal([5.0, 10.0, 20.0], song.Lines.Select(l => l.At.TotalSeconds));
    }

    [Theory]
    [InlineData("+500", 9500)] // a positive offset brings the words forward
    [InlineData("-500", 10_500)]
    [InlineData("20000", 0)] // never before the start
    [InlineData("99999999", 10_000)] // nonsense is ignored
    [InlineData("words", 10_000)]
    public void TheOffsetTagMovesEveryLine(string offset, int milliseconds) =>
        Assert.Equal(Ms(milliseconds), Assert.Single(Parse($"[offset:{offset}]\n[00:10.00]a").Lines).At);

    [Fact]
    public void LinesThatCannotBeReadAreLeftOutOfTimedLyrics()
    {
        var song = Parse("[00:01.00]good\n[xx:01.00]bad\n[00:99.00]bad\n[00:02.0000]bad\n[00:03\nloose words\n[00:04.00]good too");

        Assert.Equal(["good", "good too"], song.Lines.Select(l => l.Text));
    }

    [Fact]
    public void WordTimesAndControlCharactersAreRemovedButOtherBracketsStay() =>
        Assert.Equal("We walk <3 on", Assert.Single(Parse("[00:01.00]<00:01.00>We <00:01.50>walk <3\ton").Lines).Text);

    [Fact]
    public void AnEmptyTimedLineIsAPause()
    {
        var song = Parse("[00:01.00]words\n[00:05.00]\n[00:09.00]more words");

        Assert.Equal(["words", "", "more words"], song.Lines.Select(l => l.Text));
    }

    [Fact]
    public void TextWithoutTimesBecomesPlainLinesWithOneGapBetweenVerses()
    {
        var song = Parse("\n[ar:Nobody]\n[Chorus]\nOne line\n\n\n\nAnother line\n\n");

        Assert.False(song.IsTimed);
        Assert.Equal(["[Chorus]", "One line", "", "Another line"], song.Lines.Select(l => l.Text));
        Assert.All(song.Lines, line => Assert.Equal(TimeSpan.Zero, line.At));
    }

    [Theory]
    [InlineData("")]
    [InlineData("  \n\n ")]
    [InlineData("[ar:Nobody]\n[ti:Example]")]
    [InlineData("[00:01.00]\n[00:02.00]")]
    public void NothingUsableIsNull(string text) => Assert.Null(LrcParser.Parse(text));

    [Fact]
    public void SizeLinesAndLengthAreLimited()
    {
        Assert.Null(LrcParser.Parse(new string('a', LrcParser.MaxLength + 1)));
        Assert.Equal(LrcParser.MaxLines, Parse(string.Concat(Enumerable.Repeat("[00:01.00]a\n", LrcParser.MaxLines + 50))).Lines.Count);
        Assert.Equal(LrcParser.MaxLines, Parse(string.Concat(Enumerable.Repeat("[00:01.00]", LrcParser.MaxLines + 50)) + "a").Lines.Count);
        Assert.Equal(LrcParser.MaxLines, Parse(string.Concat(Enumerable.Repeat("a\n", LrcParser.MaxLines + 50))).Lines.Count);
        Assert.Equal(LrcParser.MaxLineLength, Assert.Single(Parse("[00:01.00]" + new string('a', 5000)).Lines).Text.Length);
    }

    // ---- which line ------------------------------------------------------------------------------------------------------

    [Theory]
    [InlineData(0, -1)]
    [InlineData(999, -1)]
    [InlineData(1000, 0)]
    [InlineData(1999, 0)]
    [InlineData(2000, 1)]
    [InlineData(3000, 3)] // two lines at once: the later one
    [InlineData(9_999_999, 3)]
    public void TheSungLineIsTheLastOneThatStarted(int milliseconds, int expected)
    {
        LyricLine[] lines = [new(Ms(1000), "a"), new(Ms(2000), "b"), new(Ms(3000), "c"), new(Ms(3000), "d")];

        Assert.Equal(expected, LyricsTimeline.LineAt(lines, Ms(milliseconds)));
        Assert.Equal(-1, LyricsTimeline.LineAt([], Ms(milliseconds)));
    }

    // ---- what is asked for -----------------------------------------------------------------------------------------------

    [Theory]
    [InlineData("Paper Boats", "Paper Boats")]
    [InlineData("Paper Boats (feat. Someone)", "Paper Boats")]
    [InlineData("Paper Boats [ft. Someone & Other]", "Paper Boats")]
    [InlineData("Paper Boats (with Someone)", "Paper Boats")]
    [InlineData("Paper Boats feat. Someone", "Paper Boats")]
    [InlineData("Paper Boats - Remastered 2011", "Paper Boats")]
    [InlineData("Paper Boats - 2011 Remaster", "Paper Boats")]
    [InlineData("Paper Boats (Remastered 2011)", "Paper Boats")]
    [InlineData("Paper Boats (2011 Remaster)", "Paper Boats")]
    [InlineData("Paper Boats (Official Video)", "Paper Boats")]
    [InlineData("Paper Boats (Official Lyric Video) [HD]", "Paper Boats")]
    [InlineData("Paper Boats (With Me)", "Paper Boats (With Me)")] // part of the name
    [InlineData("Paper Boats (Live)", "Paper Boats (Live)")] // sung at other times
    [InlineData("Paper Boats - Night Remix", "Paper Boats - Night Remix")]
    [InlineData("Leftover Feature", "Leftover Feature")]
    [InlineData("(feat. Someone)", "(feat. Someone)")] // never empty
    public void TitlesLoseWhatPlayersAdd(string title, string expected) => Assert.Equal(expected, LyricsQueryCleaner.CleanTitle(title));

    [Fact]
    public void TheAlbumBehindAnAppleMusicArtistIsSplitOff()
    {
        var query = LyricsQueryCleaner.Create("Paper Boats", "The Nobodies — Low Tide - Single", null, TimeSpan.FromSeconds(200.4));

        Assert.Equal(new LyricsQuery("Paper Boats", "The Nobodies", "Low Tide", TimeSpan.FromSeconds(200)), query);
    }

    [Fact]
    public void AKnownAlbumWinsAndOrdinaryDashesStayInTheName()
    {
        Assert.Equal("Known", LyricsQueryCleaner.Create("a", "b — Other", "Known", null)?.Album);
        var query = LyricsQueryCleaner.Create("a", "No-Body - Two", " ", TimeSpan.Zero);
        Assert.Equal(new LyricsQuery("a", "No-Body - Two", null, null), query);
        Assert.Equal("Nobody", LyricsQueryCleaner.Create("a", "Nobody - Topic", null, null)?.Artist);
    }

    [Theory]
    [InlineData(null, "Nobody")]
    [InlineData(" ", "Nobody")]
    [InlineData("Paper Boats", null)]
    [InlineData("Paper Boats", "")]
    public void WithoutATitleOrAnArtistThereIsNothingToAsk(string? title, string? artist) =>
        Assert.Null(LyricsQueryCleaner.Create(title, artist, "Low Tide", TimeSpan.FromSeconds(200)));

    [Fact]
    public void NoTextFormGivesAwayWhatIsPlayed()
    {
        var line = new LyricLine(TimeSpan.Zero, "secret");
        var song = new SongLyrics([line], false);
        object[] all = [new LyricsQuery("secret", "secret", "secret", null), line, song, new LyricsAnswer(LyricsOutcome.Found, song)];

        Assert.All(all, item => Assert.DoesNotContain("secret", item.ToString(), StringComparison.Ordinal));
    }
}
