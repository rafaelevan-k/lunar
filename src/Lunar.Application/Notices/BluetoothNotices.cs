namespace Lunar.Application.Notices;

/// <summary>
/// When a Bluetooth device gives a notice (ADR-0038): each time it connects, but not again within 30 seconds, because a device at the edge of its range
/// connects over and over. The names are kept in memory for that time only. Not thread-safe.
/// </summary>
public sealed class BluetoothNotices(TimeProvider time)
{
    public static readonly TimeSpan Quiet = TimeSpan.FromSeconds(30);

    private readonly Dictionary<string, DateTimeOffset> _seen = new(StringComparer.Ordinal);

    public Notice? Connected(string? name)
    {
        var now = time.GetUtcNow();
        foreach (var old in _seen.Where(seen => now - seen.Value >= Quiet).Select(seen => seen.Key).ToList())
            _seen.Remove(old);

        var clean = Clean(name);
        var again = _seen.ContainsKey(clean ?? string.Empty);
        _seen[clean ?? string.Empty] = now;
        return again ? null : new Notice(NoticeKind.BluetoothConnected, Name: clean);
    }

    public void Reset() => _seen.Clear();

    // The device chooses its own name: one line of it, without control characters, and no longer than a pill could ever show.
    private static string? Clean(string? name)
    {
        var text = new string([.. (name ?? string.Empty).Where(c => !char.IsControl(c)).Take(60)]).Trim();
        return text.Length == 0 ? null : text;
    }
}
