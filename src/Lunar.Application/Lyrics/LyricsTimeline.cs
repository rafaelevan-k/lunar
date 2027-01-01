namespace Lunar.Application.Lyrics;

/// <summary>Which line of timed lyrics is sung. Pure.</summary>
public static class LyricsTimeline
{
    /// <summary>
    /// The last line that has started at <paramref name="position"/>, or -1 before the first one. <paramref name="lines"/> is sorted by time.
    /// </summary>
    public static int LineAt(IReadOnlyList<LyricLine> lines, TimeSpan position)
    {
        ArgumentNullException.ThrowIfNull(lines);
        var low = 0;
        var high = lines.Count;
        while (low < high)
        {
            var middle = low + ((high - low) / 2);
            if (lines[middle].At <= position)
                low = middle + 1;
            else
                high = middle;
        }

        return low - 1;
    }
}
