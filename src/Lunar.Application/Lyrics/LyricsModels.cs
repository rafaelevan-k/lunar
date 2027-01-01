namespace Lunar.Application.Lyrics;

/// <summary>
/// What a song is looked up by (ADR-0046). What someone listens to is private: the text form says nothing, so it cannot slip into a log.
/// </summary>
/// <param name="Title">The title, without additions such as "(feat. …)" or "- Remastered 2011".</param>
/// <param name="Artist">The artist.</param>
/// <param name="Album">The album, or null when the player does not say.</param>
/// <param name="Duration">The length in whole seconds, or null when the player does not say.</param>
public sealed record LyricsQuery(string Title, string Artist, string? Album, TimeSpan? Duration)
{
    public override string ToString() => nameof(LyricsQuery);
}

/// <summary>One line of lyrics and when it is sung. Without times <paramref name="At"/> is zero. An empty text is a pause in the singing.</summary>
public sealed record LyricLine(TimeSpan At, string Text)
{
    public override string ToString() => nameof(LyricLine);
}

/// <summary>A song's lyrics, in order.</summary>
/// <param name="Lines">The lines; with times they are sorted by them.</param>
/// <param name="IsTimed">True when every line says when it is sung.</param>
public sealed record SongLyrics(IReadOnlyList<LyricLine> Lines, bool IsTimed)
{
    public override string ToString() => nameof(SongLyrics);
}

/// <summary>How far the lyrics of one song may be shifted in time (ADR-0047).</summary>
public static class LyricsShift
{
    /// <summary>The most in either direction: more than this is another recording, not a small difference.</summary>
    public static readonly TimeSpan Limit = TimeSpan.FromSeconds(5);

    /// <summary>One press of a button.</summary>
    public static readonly TimeSpan Step = TimeSpan.FromMilliseconds(500);

    public static TimeSpan Clamp(TimeSpan shift) => shift > Limit ? Limit : shift < -Limit ? -Limit : shift;
}

/// <summary>How a lookup ended, when nothing went wrong.</summary>
public enum LyricsOutcome
{
    /// <summary>There are lyrics.</summary>
    Found,

    /// <summary>Every source that may be asked was asked, and none has them.</summary>
    NoneFound,

    /// <summary>This PC has none, and the user has not allowed asking the internet.</summary>
    NotAllowed
}

/// <summary>The answer to one lookup: <paramref name="Lyrics"/> is set only when they were found.</summary>
public sealed record LyricsAnswer(LyricsOutcome Outcome, SongLyrics? Lyrics)
{
    public override string ToString() => $"{nameof(LyricsAnswer)} {Outcome}";
}
