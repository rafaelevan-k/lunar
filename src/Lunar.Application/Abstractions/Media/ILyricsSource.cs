using Lunar.Application.Lyrics;
using Lunar.Domain.Shared;

namespace Lunar.Application.Abstractions.Media;

/// <summary>
/// One place lyrics can come from (ADR-0046): this PC, or a service on the internet. Implementations never log what is looked up or found.
/// </summary>
public interface ILyricsSource
{
    /// <summary>The lyrics of a song; success with null when there are none. A failure is typed (offline, timeout, refused).</summary>
    Task<Result<SongLyrics?>> FindAsync(LyricsQuery query, CancellationToken ct);
}
