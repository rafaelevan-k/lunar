using Lunar.Application.Abstractions.Media;
using Lunar.Application.Lyrics;
using Lunar.Domain.Shared;
using Xunit;

namespace Lunar.Application.Tests.Lyrics;

// BE-64, ADR-0046: this PC first, and the service once for each song.
public sealed class LyricsCachingTests
{
    private static readonly LyricsQuery Song = new("Paper Moon", "The Examples", null, null);
    private static readonly SongLyrics Words = new([new LyricLine(TimeSpan.Zero, "one")], IsTimed: false);

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private sealed class Source(Result<SongLyrics?> answer) : ILyricsSource
    {
        public int Calls { get; private set; }

        public Task<Result<SongLyrics?>> FindAsync(LyricsQuery query, CancellationToken ct)
        {
            Calls++;
            return Task.FromResult(answer);
        }
    }

    private sealed class Cache : ILyricsCache
    {
        public CachedLyrics? Entry { get; set; }

        public bool Broken { get; init; }

        public Task<Result<CachedLyrics?>> ReadAsync(LyricsQuery query, CancellationToken ct) =>
            Task.FromResult(Broken ? Result.Failure<CachedLyrics?>(new OperationError(ErrorCode.IoFailure, "broken")) : Result.Success(Entry));

        public Task<Result> SaveAsync(LyricsQuery query, SongLyrics? lyrics, CancellationToken ct)
        {
            if (Broken)
                return Task.FromResult(Result.Failure(new OperationError(ErrorCode.IoFailure, "broken")));
            Entry = new CachedLyrics(lyrics);
            return Task.FromResult(Result.Success());
        }

        public Task<Result> ClearAsync(CancellationToken ct)
        {
            Entry = null;
            return Task.FromResult(Result.Success());
        }
    }

    private static Result<SongLyrics?> Failed => Result.Failure<SongLyrics?>(new OperationError(ErrorCode.DeviceUnavailable, "offline", retryable: true));

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task TheServiceIsAskedOnceForEachSong(bool known)
    {
        var online = new Source(Result.Success(known ? Words : null));
        var caching = new CachingLyricsSource(online, new Cache());

        var first = await caching.FindAsync(Song, Ct);
        var second = await caching.FindAsync(Song, Ct);

        Assert.Equal(1, online.Calls);
        Assert.Equal(known ? Words : null, first.Value);
        Assert.Equal(first.Value, second.Value);
    }

    [Fact]
    public async Task AFailureIsNotKept()
    {
        var online = new Source(Failed);
        var cache = new Cache();
        var caching = new CachingLyricsSource(online, cache);

        Assert.True((await caching.FindAsync(Song, Ct)).IsFailure);
        await caching.FindAsync(Song, Ct);

        Assert.Null(cache.Entry);
        Assert.Equal(2, online.Calls);
    }

    [Fact]
    public async Task ABrokenCacheStillGivesTheAnswer() =>
        Assert.Equal(Words, (await new CachingLyricsSource(new Source(Result.Success<SongLyrics?>(Words)), new Cache { Broken = true }).FindAsync(Song, Ct)).Value);

    [Fact]
    public async Task TheUsersOwnFileWinsOverWhatWasKept()
    {
        var own = new SongLyrics([new LyricLine(TimeSpan.Zero, "mine")], IsTimed: false);
        var cache = new Cache { Entry = new CachedLyrics(Words) };

        Assert.Equal(own, (await new OfflineLyricsSource(new Source(Result.Success<SongLyrics?>(own)), cache).FindAsync(Song, Ct)).Value);
        Assert.Equal(Words, (await new OfflineLyricsSource(new Source(Result.Success<SongLyrics?>(null)), cache).FindAsync(Song, Ct)).Value);
        Assert.Equal(Words, (await new OfflineLyricsSource(new Source(Failed), cache).FindAsync(Song, Ct)).Value);
    }

    [Fact]
    public async Task HavingNothingHereIsNoFailure()
    {
        var found = await new OfflineLyricsSource(new Source(Failed), new Cache { Broken = true }).FindAsync(Song, Ct);

        Assert.True(found.IsSuccess);
        Assert.Null(found.Value);
    }
}
