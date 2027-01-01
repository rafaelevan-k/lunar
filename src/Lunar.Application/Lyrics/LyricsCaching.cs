using Lunar.Application.Abstractions.Media;
using Lunar.Domain.Shared;

namespace Lunar.Application.Lyrics;

/// <summary>Everything this PC has: the user's own files first, then what was found online earlier. Sends nothing (ADR-0046).</summary>
public sealed class OfflineLyricsSource : ILyricsSource
{
    private readonly ILyricsSource _files;
    private readonly ILyricsCache _cache;

    public OfflineLyricsSource(ILyricsSource files, ILyricsCache cache)
    {
        ArgumentNullException.ThrowIfNull(files);
        ArgumentNullException.ThrowIfNull(cache);
        _files = files;
        _cache = cache;
    }

    public async Task<Result<SongLyrics?>> FindAsync(LyricsQuery query, CancellationToken ct)
    {
        var own = await _files.FindAsync(query, ct).ConfigureAwait(false);
        if (own.IsSuccess && own.Value is not null)
            return own;
        if (ct.IsCancellationRequested)
            return Result.Cancelled<SongLyrics?>();

        // A folder or a cache that cannot be read is the same as having nothing: the next source may still know.
        var kept = await _cache.ReadAsync(query, ct).ConfigureAwait(false);
        return Result.Success(kept.IsSuccess ? kept.Value?.Lyrics : null);
    }
}

/// <summary>The online service, asked once for each song: its answer is kept, also when it had none (ADR-0046).</summary>
public sealed class CachingLyricsSource : ILyricsSource
{
    private readonly ILyricsSource _online;
    private readonly ILyricsCache _cache;

    public CachingLyricsSource(ILyricsSource online, ILyricsCache cache)
    {
        ArgumentNullException.ThrowIfNull(online);
        ArgumentNullException.ThrowIfNull(cache);
        _online = online;
        _cache = cache;
    }

    public async Task<Result<SongLyrics?>> FindAsync(LyricsQuery query, CancellationToken ct)
    {
        var kept = await _cache.ReadAsync(query, ct).ConfigureAwait(false);
        if (kept.IsSuccess && kept.Value is { } entry)
            return Result.Success(entry.Lyrics);

        var found = await _online.FindAsync(query, ct).ConfigureAwait(false);
        if (found.IsSuccess && !ct.IsCancellationRequested)
            await _cache.SaveAsync(query, found.Value, ct).ConfigureAwait(false); // a full disk only means asking again next time
        return found;
    }
}
