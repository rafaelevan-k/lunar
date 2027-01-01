using Lunar.Application.Lyrics;
using Lunar.Domain.Shared;

namespace Lunar.Application.Abstractions.Media;

/// <summary>What was kept for a track. <see cref="Lyrics"/> is null when the service was asked and had none.</summary>
public sealed record CachedLyrics(SongLyrics? Lyrics);

/// <summary>
/// Lyrics found earlier, kept on this PC so that a song is asked for only once (ADR-0046). Entries do not name the track. Never throws for expected
/// failures. Thread-safe.
/// </summary>
public interface ILyricsCache
{
    /// <summary>The entry for this track and length; a success with null when there is none.</summary>
    Task<Result<CachedLyrics?>> ReadAsync(LyricsQuery query, CancellationToken ct);

    /// <summary>Keeps an answer, or that there was none. The oldest entries go when there are too many.</summary>
    Task<Result> SaveAsync(LyricsQuery query, SongLyrics? lyrics, CancellationToken ct);

    /// <summary>Removes every entry.</summary>
    Task<Result> ClearAsync(CancellationToken ct);
}
