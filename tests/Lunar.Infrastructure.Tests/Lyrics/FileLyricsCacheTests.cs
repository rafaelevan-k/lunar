using Lunar.Application.Lyrics;
using Lunar.Infrastructure.Lyrics;
using Xunit;

namespace Lunar.Infrastructure.Tests.Lyrics;

// BE-64, ADR-0046: lyrics found online are kept, so a song is asked for only once. The words are invented.
public sealed class FileLyricsCacheTests : IDisposable
{
    private static readonly LyricsQuery Song = new("Paper Moon", "The Examples", "First Album", TimeSpan.FromSeconds(200));
    private static readonly SongLyrics Words = new([new LyricLine(TimeSpan.FromSeconds(1), "one"), new LyricLine(TimeSpan.FromSeconds(2.5), "two")], IsTimed: true);

    private readonly string _root = Directory.CreateTempSubdirectory("lunar-lyrics-cache-").FullName;
    private readonly Clock _clock = new();
    private readonly FileLyricsCache _cache;

    public FileLyricsCacheTests() => _cache = new FileLyricsCache(_root, _clock);

    private sealed class Clock : TimeProvider
    {
        public DateTimeOffset Now { get; set; } = DateTimeOffset.UtcNow;

        public override DateTimeOffset GetUtcNow() => Now;
    }

    private string Folder => Path.Combine(_root, "lyrics");

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public void Dispose()
    {
        _cache.Dispose();
        Directory.Delete(_root, recursive: true);
    }

    [Fact]
    public async Task WhatWasKeptComesBackAlsoAfterARestart()
    {
        Assert.True((await _cache.SaveAsync(Song, Words, Ct)).IsSuccess);

        using var next = new FileLyricsCache(_root, _clock);
        var kept = (await next.ReadAsync(Song with { Title = " PAPER moon", Duration = TimeSpan.FromSeconds(201) }, Ct)).Value;

        Assert.True(kept!.Lyrics!.IsTimed);
        Assert.Equal(Words.Lines, kept.Lyrics.Lines);
    }

    [Theory]
    [InlineData("Paper Moon", "Somebody Else", 200)]
    [InlineData("Other", "The Examples", 200)]
    [InlineData("Paper Moon", "The Examples", 260)]
    public async Task AnotherSongOrAnotherRecordingHasNoEntry(string title, string artist, int seconds)
    {
        await _cache.SaveAsync(Song, Words, Ct);

        Assert.Null((await _cache.ReadAsync(new LyricsQuery(title, artist, null, TimeSpan.FromSeconds(seconds)), Ct)).Value);
    }

    [Fact]
    public async Task TheFilesDoNotNameTheTrack()
    {
        await _cache.SaveAsync(Song, Words, Ct);

        var file = Assert.Single(Directory.GetFiles(Folder));
        foreach (var text in new[] { Path.GetFileName(file), await File.ReadAllTextAsync(file, Ct) })
        {
            Assert.DoesNotContain("Paper", text, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("Examples", text, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("Album", text, StringComparison.OrdinalIgnoreCase);
        }
    }

    [Fact]
    public async Task HavingNoneIsBelievedForAWeek()
    {
        await _cache.SaveAsync(Song, null, Ct);
        var kept = (await _cache.ReadAsync(Song, Ct)).Value;
        Assert.NotNull(kept);
        Assert.Null(kept.Lyrics);

        _clock.Now += TimeSpan.FromDays(8);

        Assert.Null((await _cache.ReadAsync(Song, Ct)).Value);
    }

    [Fact]
    public async Task ADamagedFileIsLikeNoneAndIsReplaced()
    {
        await _cache.SaveAsync(Song, Words, Ct);
        await File.WriteAllTextAsync(Assert.Single(Directory.GetFiles(Folder)), "{ broken", Ct);
        Assert.Null((await _cache.ReadAsync(Song, Ct)).Value);

        await _cache.SaveAsync(Song, Words, Ct);

        Assert.NotNull((await _cache.ReadAsync(Song, Ct)).Value);
    }

    [Fact]
    public async Task OnlyTheNewestStay()
    {
        Directory.CreateDirectory(Folder);
        for (var i = 0; i < FileLyricsCache.MaxEntries; i++)
        {
            var path = Path.Combine(Folder, i.ToString("x64", System.Globalization.CultureInfo.InvariantCulture) + ".json");
            await File.WriteAllTextAsync(path, "{}", Ct);
            File.SetLastWriteTimeUtc(path, _clock.Now.UtcDateTime.AddDays(-1).AddSeconds(i));
        }

        await _cache.SaveAsync(Song, Words, Ct);

        Assert.Equal(FileLyricsCache.MaxEntries, Directory.GetFiles(Folder).Length);
        Assert.False(File.Exists(Path.Combine(Folder, new string('0', 64) + ".json")));
        Assert.NotNull((await _cache.ReadAsync(Song, Ct)).Value);
    }

    [Fact]
    public async Task ClearingRemovesTheEntriesAndNothingElse()
    {
        Assert.True((await _cache.ClearAsync(Ct)).IsSuccess);
        await _cache.SaveAsync(Song, Words, Ct);
        var other = Path.Combine(Folder, "mine.txt");
        await File.WriteAllTextAsync(other, "keep", Ct);

        Assert.True((await _cache.ClearAsync(Ct)).IsSuccess);

        Assert.Equal([other], Directory.GetFiles(Folder));
        Assert.Null((await _cache.ReadAsync(Song, Ct)).Value);
    }
}
