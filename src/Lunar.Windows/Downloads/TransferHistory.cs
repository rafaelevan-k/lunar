namespace Lunar.Windows.Downloads;

/// <summary>The last readings of a counter that only grows, and what follows from them. Pure.</summary>
internal sealed class TransferHistory
{
    /// <summary>The speed is that of the last few seconds: steady enough to read, and soon right.</summary>
    private static readonly TimeSpan Span = TimeSpan.FromSeconds(4);

    /// <summary>A line of the log may be read a while after it was written.</summary>
    private static readonly TimeSpan Kept = TimeSpan.FromSeconds(15);

    private readonly List<(DateTime At, long Count)> _readings = [];

    public long? Last => _readings.Count > 0 ? _readings[^1].Count : null;

    /// <returns>False when the counting began anew: another process, or another clock.</returns>
    public bool Add(DateTime at, long count)
    {
        var goesOn = _readings.Count == 0 || (count >= _readings[^1].Count && at >= _readings[^1].At);
        if (!goesOn)
            _readings.Clear();
        _readings.Add((at, count));
        _readings.RemoveAll(reading => at - reading.At > Kept);
        return goesOn;
    }

    public void Clear() => _readings.Clear();

    /// <summary>In bytes per second; null until there are two readings with some time between them.</summary>
    public double? Speed()
    {
        if (_readings.Count < 2)
            return null;
        var last = _readings[^1];
        var first = _readings.First(reading => last.At - reading.At <= Span);
        if (first == last)
            first = _readings[^2];
        var seconds = (last.At - first.At).TotalSeconds;
        return seconds >= 0.5 ? (last.Count - first.Count) / seconds : null;
    }

    /// <summary>What the counter showed then; null when that is before the first reading.</summary>
    public long? At(DateTime moment)
    {
        for (var i = _readings.Count - 1; i >= 0; i--)
        {
            var (at, count) = _readings[i];
            if (at > moment)
                continue;
            if (i == _readings.Count - 1)
                return count;
            var next = _readings[i + 1];
            return count + (long)((next.Count - count) * ((moment - at) / (next.At - at)));
        }

        return null;
    }
}
