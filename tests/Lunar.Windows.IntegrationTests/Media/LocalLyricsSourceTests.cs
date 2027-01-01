using Lunar.Application.Lyrics;
using Lunar.Windows.Media;
using Xunit;

namespace Lunar.Windows.IntegrationTests.Media;

// BE-64, ADR-0046: lyrics that are already in the Music folder, tried on a folder of its own. The words are invented.
public sealed class LocalLyricsSourceTests : IDisposable
{
    private readonly string _folder = Directory.CreateTempSubdirectory("lunar-lyrics-").FullName;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static readonly LyricsQuery Song = new("Paper Moon", "The Examples", null, TimeSpan.FromSeconds(200));

    public void Dispose() => Directory.Delete(_folder, recursive: true);

    private void Put(string name, string text)
    {
        var path = Path.Combine(_folder, name);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, text);
    }

    private async Task<SongLyrics?> FindAsync(LyricsQuery? query = null)
    {
        var found = await new LocalLyricsSource(_folder, log: null).FindAsync(query ?? Song, Ct);
        Assert.True(found.IsSuccess);
        return found.Value;
    }

    [Theory]
    [InlineData("The Examples - Paper Moon.lrc")]
    [InlineData("paper moon.LRC")]
    [InlineData("07 Paper Moon.lrc")]
    [InlineData(@"Albums\First\07. Paper Moon.lrc")]
    public async Task ALyricsFileOfTheTrackIsFound(string name)
    {
        Put(name, "[00:01.00]one\n[00:02.00]two");

        var found = await FindAsync();

        Assert.True(found!.IsTimed);
        Assert.Equal(2, found.Lines.Count);
    }

    [Theory]
    [InlineData("Paper Moon Rising.lrc")]
    [InlineData("Somebody Else - Paper Moon.lrc")]
    [InlineData("Other.lrc")]
    [InlineData("Paper Moon.txt")]
    public async Task AnotherSongIsNotTaken(string name)
    {
        Put(name, "[00:01.00]one");

        Assert.Null(await FindAsync());
    }

    [Fact]
    public async Task ADamagedMusicFileIsNoLyrics()
    {
        Put("Paper Moon.mp3", "this is not music");

        Assert.Null(await FindAsync());
    }

    [Fact]
    public async Task AMissingFolderOrAnEmptyTitleFindsNothing()
    {
        Assert.Null((await new LocalLyricsSource(Path.Combine(_folder, "gone"), log: null).FindAsync(Song, Ct)).Value);
        Assert.Null(await FindAsync(Song with { Title = "" }));
    }

    [Fact]
    public async Task ACancelledSearchStops()
    {
        Put("Paper Moon.lrc", "[00:01.00]one");
        using var stopped = new CancellationTokenSource();
        await stopped.CancelAsync();

        Assert.True((await new LocalLyricsSource(_folder, log: null).FindAsync(Song, stopped.Token)).IsFailure);
    }
}
