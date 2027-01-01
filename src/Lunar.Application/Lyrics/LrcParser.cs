using System.Globalization;
using System.Text;

namespace Lunar.Application.Lyrics;

/// <summary>
/// Reads lyrics in the LRC format ("[01:02.50]words"), or plain lines without times (ADR-0046). Pure and bounded: the text comes from a file or
/// from the internet, so its length, its number of lines and each line are limited, and a line it cannot read is left out.
/// </summary>
public static class LrcParser
{
    /// <summary>A longer text is not lyrics and is refused whole.</summary>
    public const int MaxLength = 256 * 1024;

    /// <summary>More lines than any song has; the rest is dropped.</summary>
    public const int MaxLines = 600;

    /// <summary>A longer line is cut.</summary>
    public const int MaxLineLength = 300;

    private static readonly TimeSpan MaxOffset = TimeSpan.FromMinutes(1);

    /// <summary>
    /// The lyrics, timed when at least one line has a time (lines without one are then left out); null when there is nothing usable.
    /// A line with several times is repeated at each of them.
    /// </summary>
    public static SongLyrics? Parse(string text)
    {
        if (string.IsNullOrWhiteSpace(text) || text.Length > MaxLength)
            return null;

        var timed = new List<LyricLine>();
        var plain = new List<LyricLine>();
        var offset = TimeSpan.Zero;
        var stamps = new List<TimeSpan>();
        foreach (var raw in text.AsSpan().EnumerateLines())
        {
            var rest = raw.Trim().TrimStart('\uFEFF');
            stamps.Clear();
            while (TryReadStamp(rest, out var at, out var length))
            {
                if (stamps.Count < MaxLines)
                    stamps.Add(at);
                rest = rest[length..].TrimStart();
            }

            if (stamps.Count == 0)
            {
                if (TryReadTag(rest, out var name, out var value))
                {
                    if (name.Equals("offset", StringComparison.OrdinalIgnoreCase))
                        offset = ReadOffset(value);
                }
                else if (plain.Count < MaxLines)
                {
                    plain.Add(new LyricLine(TimeSpan.Zero, Clean(rest)));
                }

                continue;
            }

            var words = Clean(rest);
            foreach (var at in stamps)
            {
                if (timed.Count < MaxLines)
                    timed.Add(new LyricLine(at, words));
            }
        }

        return timed.Count > 0 ? Timed(timed, offset) : Plain(plain);
    }

    // A positive offset means that the words come earlier. The sort is stable, so lines at the same time keep their order.
    private static SongLyrics? Timed(List<LyricLine> lines, TimeSpan offset)
    {
        if (lines.TrueForAll(line => line.Text.Length == 0))
            return null;
        return new SongLyrics(
            [.. lines.Select(line => line with { At = line.At > offset ? line.At - offset : TimeSpan.Zero }).OrderBy(line => line.At)],
            IsTimed: true);
    }

    // Blank lines separate verses: one is kept between two of them, none at the ends.
    private static SongLyrics? Plain(List<LyricLine> lines)
    {
        var kept = new List<LyricLine>(lines.Count);
        foreach (var line in lines)
        {
            if (line.Text.Length > 0 || (kept.Count > 0 && kept[^1].Text.Length > 0))
                kept.Add(line);
        }

        if (kept.Count > 0 && kept[^1].Text.Length == 0)
            kept.RemoveAt(kept.Count - 1);
        return kept.Count == 0 ? null : new SongLyrics(kept, IsTimed: false);
    }

    // [m:ss], [mm:ss.x], [mm:ss.xx], [mm:ss.xxx] and the variant with a colon before the fraction.
    private static bool TryReadStamp(ReadOnlySpan<char> text, out TimeSpan at, out int length)
    {
        at = TimeSpan.Zero;
        length = 0;
        if (text.Length < 6 || text[0] != '[')
            return false;
        var end = text.IndexOf(']');
        if (end < 0)
            return false;

        var body = text[1..end].Trim();
        var colon = body.IndexOf(':');
        if (colon is < 1 or > 3 || !TryReadNumber(body[..colon], out var minutes))
            return false;
        var rest = body[(colon + 1)..];
        var dot = rest.IndexOfAny('.', ':');
        var whole = dot < 0 ? rest : rest[..dot];
        if (whole.Length is < 1 or > 2 || !TryReadNumber(whole, out var seconds) || seconds > 59)
            return false;

        var milliseconds = 0;
        if (dot >= 0)
        {
            var fraction = rest[(dot + 1)..];
            if (fraction.Length is < 1 or > 3 || !TryReadNumber(fraction, out milliseconds))
                return false;
            milliseconds *= fraction.Length switch
            {
                1 => 100,
                2 => 10,
                _ => 1
            };
        }

        at = new TimeSpan(0, 0, minutes, seconds, milliseconds);
        length = end + 1;
        return true;
    }

    // [ar:…], [ti:…], [offset:+250]: a whole line with a name of letters before the colon. "[Chorus]" is not one and stays a line.
    private static bool TryReadTag(ReadOnlySpan<char> line, out ReadOnlySpan<char> name, out ReadOnlySpan<char> value)
    {
        name = value = default;
        if (line.Length < 3 || line[0] != '[' || line[^1] != ']')
            return false;
        var body = line[1..^1];
        var colon = body.IndexOf(':');
        if (colon < 1)
            return false;
        name = body[..colon].Trim();
        foreach (var c in name)
        {
            if (!char.IsAsciiLetter(c) && c != '#')
                return false;
        }

        value = body[(colon + 1)..].Trim();
        return true;
    }

    private static TimeSpan ReadOffset(ReadOnlySpan<char> value)
    {
        if (!int.TryParse(value, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var milliseconds))
            return TimeSpan.Zero;
        var offset = TimeSpan.FromMilliseconds((double)milliseconds);
        return offset > MaxOffset || offset < -MaxOffset ? TimeSpan.Zero : offset;
    }

    private static bool TryReadNumber(ReadOnlySpan<char> text, out int value) =>
        int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out value);

    // Without the times some files put before each word ("<01:02.50>"), without control characters, and not endless.
    private static string Clean(ReadOnlySpan<char> text)
    {
        var builder = new StringBuilder(Math.Min(text.Length, MaxLineLength));
        for (var i = 0; i < text.Length && builder.Length < MaxLineLength; i++)
        {
            var c = text[i];
            if (c == '<' && WordStampLength(text[i..]) is var skip and > 0)
            {
                i += skip - 1;
                continue;
            }

            if (char.IsControl(c))
                c = ' ';
            if (c != ' ' || (builder.Length > 0 && builder[^1] != ' '))
                builder.Append(c);
        }

        if (builder.Length > 0 && char.IsHighSurrogate(builder[^1]))
            builder.Length--; // never half a character
        return builder.ToString().TrimEnd();
    }

    private static int WordStampLength(ReadOnlySpan<char> text)
    {
        var end = text.IndexOf('>');
        if (end is < 5 or > 11)
            return 0;
        foreach (var c in text[1..end])
        {
            if (!char.IsAsciiDigit(c) && c is not (':' or '.'))
                return 0;
        }

        return end + 1;
    }
}
