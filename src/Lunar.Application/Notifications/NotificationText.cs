using System.Text;

namespace Lunar.Application.Notifications;

/// <summary>Makes the text of a notification safe to show in one line of limited length: the app that sent it chooses it freely (ADR-0045).</summary>
public static class NotificationText
{
    public const int MaxName = 60;
    public const int MaxTitle = 120;
    public const int MaxBody = 300;

    /// <summary>
    /// Line breaks and tabs become one space, other control characters and the marks that turn the writing direction go away, and the rest is cut to
    /// <paramref name="max"/> characters with an ellipsis, never through the middle of an emoji.
    /// </summary>
    public static string Clean(string? text, int max)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(max, 1);
        if (string.IsNullOrWhiteSpace(text))
            return string.Empty;

        var clean = new StringBuilder(Math.Min(text.Length, max + 1));
        foreach (var c in text)
        {
            if (char.IsWhiteSpace(c))
            {
                if (clean.Length > 0 && clean[^1] != ' ')
                    clean.Append(' ');
            }
            else if (!char.IsControl(c) && !TurnsDirection(c))
            {
                clean.Append(c);
            }

            if (clean.Length > max + 1)
                break; // enough to know that it is too long
        }

        var line = clean.ToString().TrimEnd();
        if (line.Length <= max)
            return line;

        var end = max - 1;
        if (end > 0 && char.IsHighSurrogate(line[end - 1]))
            end--;
        return line[..end].TrimEnd() + "\u2026";
    }

    private static bool TurnsDirection(char c) => c is '\u200E' or '\u200F' or (>= '\u202A' and <= '\u202E') or (>= '\u2066' and <= '\u2069');
}
