using System.Globalization;
using System.Text;
using Lunar.Application.Abstractions.Diagnostics;
using Lunar.Application.Abstractions.Media;
using Lunar.Application.Lyrics;
using Lunar.Domain.Shared;
using Windows.Storage;
using FileAttributes = System.IO.FileAttributes;

namespace Lunar.Windows.Media;

/// <summary>
/// Lyrics that are already on this PC (ADR-0046): an .lrc file in the user's Music folder, or the lyrics inside a music file there. Always asked first,
/// so nothing is sent for music the user keeps. Reads only, never follows links out of the folder, and looks at no more than
/// <see cref="MaxFiles"/> files. Names and contents are never logged.
/// </summary>
public sealed class LocalLyricsSource : ILyricsSource
{
    internal const int MaxFiles = 20_000;
    private const int MaxTagged = 20;
    private const long MaxLyricsBytes = 512 * 1024;
    private const double SameRecordingSeconds = 5;
    private const string LyricsProperty = "System.Music.Lyrics";
    private const string TitleProperty = "System.Title";
    private const string ArtistProperty = "System.Music.Artist";
    private const string DurationProperty = "System.Media.Duration";

    private static readonly EnumerationOptions Everything = new()
    {
        RecurseSubdirectories = true,
        IgnoreInaccessible = true,
        MaxRecursionDepth = 8,
        AttributesToSkip = FileAttributes.Hidden | FileAttributes.System | FileAttributes.ReparsePoint | FileAttributes.Offline
    };

    private static readonly string[] MusicTypes = [".mp3", ".m4a", ".flac", ".wma", ".ogg", ".opus", ".aac"];

    private readonly string _folder;
    private readonly IDiagnosticLog? _log;

    public LocalLyricsSource(IDiagnosticLog? log = null)
        : this(System.Environment.GetFolderPath(System.Environment.SpecialFolder.MyMusic), log)
    {
    }

    internal LocalLyricsSource(string folder, IDiagnosticLog? log)
    {
        _folder = folder;
        _log = log;
    }

    public Task<Result<SongLyrics?>> FindAsync(LyricsQuery query, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(query);
        return Task.Run(() => FindCoreAsync(query, ct), CancellationToken.None);
    }

    private async Task<Result<SongLyrics?>> FindCoreAsync(LyricsQuery query, CancellationToken ct)
    {
        var title = Plain(query.Title);
        var artist = Plain(query.Artist);
        if (title.Length == 0 || _folder.Length == 0 || !Directory.Exists(_folder))
            return Result.Success<SongLyrics?>(null);

        try
        {
            var tagged = new List<string>();
            foreach (var path in Directory.EnumerateFiles(_folder, "*", Everything).Take(MaxFiles))
            {
                ct.ThrowIfCancellationRequested();
                var type = Path.GetExtension(path);
                var isLyrics = type.Equals(".lrc", StringComparison.OrdinalIgnoreCase);
                if (!isLyrics && !MusicTypes.Contains(type, StringComparer.OrdinalIgnoreCase))
                    continue;
                var name = Plain(Path.GetFileNameWithoutExtension(path));
                if (!name.Contains(title, StringComparison.Ordinal))
                    continue;
                if (!isLyrics)
                {
                    if (tagged.Count < MaxTagged)
                        tagged.Add(path);
                }
                else if (NamesTrack(name, title, artist) && new FileInfo(path).Length <= MaxLyricsBytes
                         && LrcParser.Parse(await File.ReadAllTextAsync(path, ct).ConfigureAwait(false)) is { } found)
                {
                    return Result.Success<SongLyrics?>(found);
                }
            }

            foreach (var path in tagged)
            {
                ct.ThrowIfCancellationRequested();
                if (await FromTagsAsync(path, title, artist, query.Duration, ct).ConfigureAwait(false) is { } found)
                    return Result.Success<SongLyrics?>(found);
            }

            return Result.Success<SongLyrics?>(null);
        }
        catch (OperationCanceledException)
        {
            return Result.Cancelled<SongLyrics?>();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Security.SecurityException)
        {
            _log?.Write(new DiagnosticEvent(DiagnosticLevel.Warning, "lyrics.local.failed", "Lyrics", "Find", ErrorCode.IoFailure, ExceptionType: ex.GetType()));
            return Result.Failure<SongLyrics?>(new OperationError(ErrorCode.IoFailure, "The Music folder could not be read.", retryable: true));
        }
    }

    /// <summary>"Artist - Title", or the title alone with at most a track number: a longer name may be another song.</summary>
    internal static bool NamesTrack(string plainName, string plainTitle, string plainArtist)
    {
        if (plainArtist.Length > 0 && plainName.Contains(plainArtist, StringComparison.Ordinal))
            return true;
        var rest = plainName.Remove(plainName.IndexOf(plainTitle, StringComparison.Ordinal), plainTitle.Length);
        return rest.Length <= 3 && rest.All(char.IsDigit);
    }

    private static async Task<SongLyrics?> FromTagsAsync(string path, string title, string artist, TimeSpan? duration, CancellationToken ct)
    {
        try
        {
            var file = await StorageFile.GetFileFromPathAsync(path).AsTask(ct).ConfigureAwait(false);
            var tags = await file.Properties.RetrievePropertiesAsync([LyricsProperty, TitleProperty, ArtistProperty, DurationProperty]).AsTask(ct).ConfigureAwait(false);
            if (tags.TryGetValue(LyricsProperty, out var value) && value is string { Length: > 0 and <= (int)MaxLyricsBytes } lyrics
                && tags.TryGetValue(TitleProperty, out var tagTitle) && Plain(tagTitle as string) == title
                && SameArtist(tags.TryGetValue(ArtistProperty, out var tagArtist) ? tagArtist : null, artist)
                && SameLength(tags.TryGetValue(DurationProperty, out var tagDuration) ? tagDuration : null, duration))
            {
                return LrcParser.Parse(lyrics);
            }

            return null;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            return null; // a damaged or unsupported file is only one candidate less
        }
    }

    private static bool SameArtist(object? tag, string artist)
    {
        var names = tag switch { string one => [one], string[] many => many, _ => Array.Empty<string>() };
        return artist.Length == 0 || names.Select(Plain).Any(n => n.Length > 0 && (n.Contains(artist, StringComparison.Ordinal) || artist.Contains(n, StringComparison.Ordinal)));
    }

    // The property is in units of 100 ns.
    private static bool SameLength(object? tag, TimeSpan? duration) =>
        tag is not ulong ticks || duration is not { } wanted || wanted <= TimeSpan.Zero
        || Math.Abs(TimeSpan.FromTicks((long)Math.Min(ticks, long.MaxValue)).TotalSeconds - wanted.TotalSeconds) <= SameRecordingSeconds;

    internal static string Plain(string? text)
    {
        var plain = new StringBuilder();
        foreach (var c in (text ?? string.Empty).Normalize(NormalizationForm.FormD))
        {
            if (char.IsLetterOrDigit(c) && CharUnicodeInfo.GetUnicodeCategory(c) != UnicodeCategory.NonSpacingMark)
                plain.Append(char.ToLowerInvariant(c));
        }

        return plain.ToString();
    }
}
