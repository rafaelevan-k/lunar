namespace Lunar.Application.Dock;

/// <summary>
/// The apps pinned to the dock, in the user's order (ADR-0049). Immutable. An app is named by its app ID or, when it has none, by the full path of its
/// program; upper and lower case do not matter. Stored as one text with '|' between them, which neither may contain, so the settings stay comparable. Pure.
/// </summary>
public sealed class DockPins
{
    public const int Max = 32;
    public const int MaxKeyLength = 260;
    private const char Separator = '|';

    private readonly string[] _keys;

    private DockPins(IEnumerable<string> keys) =>
        _keys = [.. keys.Select(key => key.Trim()).Where(IsValid).Distinct(StringComparer.OrdinalIgnoreCase).Take(Max)];

    public static DockPins None { get; } = new([]);

    public IReadOnlyList<string> Keys => _keys;

    /// <summary>The pins as they are stored; empty when the user removed them all.</summary>
    public string Text => string.Join(Separator, _keys);

    /// <summary>Reads what is stored. Empty, repeated and unusable names are dropped.</summary>
    public static DockPins Parse(string? text) => string.IsNullOrEmpty(text) ? None : new(text.Split(Separator));

    public static DockPins From(IEnumerable<string> keys) => new(keys);

    public bool Contains(string key) => IndexOf(key) >= 0;

    /// <summary>The app added at the end. The same pins when it is there already, cannot be named or there is no room.</summary>
    public DockPins Add(string key) => Contains(key) || !IsValid(key.Trim()) || _keys.Length >= Max ? this : new(_keys.Append(key));

    public DockPins Remove(string key) => Contains(key) ? new(_keys.Where(other => !Same(other, key))) : this;

    /// <summary>The app moved to <paramref name="index"/>, which is kept inside the row.</summary>
    public DockPins Move(string key, int index)
    {
        var from = IndexOf(key);
        var to = Math.Clamp(index, 0, Math.Max(0, _keys.Length - 1));
        if (from < 0 || from == to)
            return this;
        var keys = _keys.ToList();
        keys.RemoveAt(from);
        keys.Insert(to, _keys[from]);
        return new(keys);
    }

    private int IndexOf(string key) => Array.FindIndex(_keys, other => Same(other, key));

    private static bool Same(string a, string b) => string.Equals(a, b.Trim(), StringComparison.OrdinalIgnoreCase);

    private static bool IsValid(string key) => key.Length is > 0 and <= MaxKeyLength && !key.Contains(Separator, StringComparison.Ordinal) && !key.Any(char.IsControl);
}
