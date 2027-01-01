using Lunar.Application.Lyrics;
using Lunar.Domain.Shared;

namespace Lunar.Application.Abstractions.Media;

/// <summary>
/// How much the lyrics of a song are shifted in time, as the user chose it (BE-67, ADR-0047). Kept next to the saved lyrics, so nothing names the
/// track and removing the saved lyrics removes this too. Never throws for expected failures. Thread-safe.
/// </summary>
public interface ILyricsShifts
{
    /// <summary>The shift of this track and length; zero when none was chosen. Positive: the lyrics come earlier.</summary>
    Task<Result<TimeSpan>> ReadShiftAsync(LyricsQuery query, CancellationToken ct);

    /// <summary>Keeps a shift; zero removes it.</summary>
    Task<Result> SaveShiftAsync(LyricsQuery query, TimeSpan shift, CancellationToken ct);
}
