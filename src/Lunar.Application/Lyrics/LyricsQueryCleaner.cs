using System.Text.RegularExpressions;

namespace Lunar.Application.Lyrics;

/// <summary>
/// Turns what a player reports into what a song is known by (ADR-0046). Players add guests, remaster years and "official video" to titles, and
/// Apple Music puts the album behind the artist. Live versions and remixes keep their name: they are sung at other times. Pure.
/// </summary>
public static partial class LyricsQueryCleaner
{
    /// <summary>The query, or null when the title or the artist is missing: then there is nothing to look a song up by.</summary>
    public static LyricsQuery? Create(string? title, string? artist, string? album, TimeSpan? duration)
    {
        if (string.IsNullOrWhiteSpace(title) || string.IsNullOrWhiteSpace(artist))
            return null;

        var (name, albumOfArtist) = SplitArtist(artist);
        if (name.Length == 0)
            return null;
        var known = string.IsNullOrWhiteSpace(album) ? albumOfArtist : CleanAlbum(album);
        TimeSpan? length = duration is { } d && d > TimeSpan.Zero ? TimeSpan.FromSeconds(Math.Round(d.TotalSeconds)) : null;
        return new LyricsQuery(CleanTitle(title), name, known, length);
    }

    /// <summary>The title without additions; as it came when nothing would be left.</summary>
    public static string CleanTitle(string title)
    {
        ArgumentNullException.ThrowIfNull(title);
        var cleaned = BracketedAddition().Replace(title, string.Empty);
        cleaned = DashedAddition().Replace(cleaned, string.Empty);
        cleaned = TrailingGuest().Replace(cleaned, string.Empty).Trim();
        return cleaned.Length == 0 ? title.Trim() : cleaned;
    }

    // "Artist — Album" is how Apple Music fills the artist field; the long dash with spaces is what tells it from a name.
    private static (string Artist, string? Album) SplitArtist(string artist)
    {
        var text = artist.Trim();
        string? album = null;
        var dash = text.IndexOf(" — ", StringComparison.Ordinal);
        if (dash > 0)
        {
            album = CleanAlbum(text[(dash + 3)..]);
            text = text[..dash].Trim();
        }

        return (TopicChannel().Replace(text, string.Empty).Trim(), album);
    }

    private static string? CleanAlbum(string album)
    {
        var cleaned = ReleaseKind().Replace(album, string.Empty).Trim();
        return cleaned.Length == 0 ? null : cleaned;
    }

    // "(with …)" only in small letters, the way players add a guest: "(With …)" is often part of the name.
    [GeneratedRegex(
        @"\s*[\(\[](?:(?-i:with)\s|(?:[^\(\)\[\]]*\b)?(?:feat|ft|featuring|remaster|remastered|official|visualizer|visualiser|lyrics?|explicit|audio|hd|4k)\b)[^\(\)\[\]]*[\)\]]",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex BracketedAddition();

    [GeneratedRegex(@"\s+[-–—]\s+(?:(?:\d{4}\s+)?(?:digital\s+|digitally\s+)?remaster(?:ed)?|feat|ft|featuring)\b.*$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex DashedAddition();

    [GeneratedRegex(@"\s+(?:feat\.?|ft\.|featuring)\s.*$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex TrailingGuest();

    [GeneratedRegex(@"\s+-\s+Topic$", RegexOptions.CultureInvariant)]
    private static partial Regex TopicChannel();

    [GeneratedRegex(@"\s+-\s+(?:Single|EP)$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex ReleaseKind();
}
