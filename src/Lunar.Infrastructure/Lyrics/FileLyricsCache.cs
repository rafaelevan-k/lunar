using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Lunar.Application.Abstractions.Media;
using Lunar.Application.Lyrics;
using Lunar.Domain.Shared;

namespace Lunar.Infrastructure.Lyrics;

/// <summary>
/// Lyrics kept in %LocalAppData%\Lunar\lyrics, one small file for each song (ADR-0046). The file name is a hash and the file does not name the
/// track, so the folder is no readable list of what was played. At most <see cref="MaxEntries"/> files; "the service had none" is believed for a week.
/// A shift in time that the user chose for a song lies next to it under the same hash (ADR-0047), at most <see cref="MaxEntries"/> of them too.
/// Thread-safe.
/// </summary>
public sealed class FileLyricsCache : ILyricsCache, ILyricsShifts, IDisposable
{
    internal const int MaxEntries = 500;
    private const long MaxBytes = 1024 * 1024;
    private const long MaxShiftBytes = 1024;
    private const string ShiftSuffix = ".shift";
    private const double SameRecordingSeconds = 3;
    private static readonly TimeSpan NoneIsValidFor = TimeSpan.FromDays(7);

    private readonly string _folder;
    private readonly TimeProvider _time;
    private readonly SemaphoreSlim _gate = new(1, 1);

    public FileLyricsCache(string? appDataFolder = null, TimeProvider? time = null)
    {
        var root = appDataFolder ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Lunar");
        _folder = Path.Combine(root, "lyrics");
        _time = time ?? TimeProvider.System;
    }

    private sealed record Entry(double? Seconds, bool Timed, IReadOnlyList<Line>? Lines);

    private sealed record Line(long Ms, string Text);

    private sealed record Shift(double? Seconds, long Ms);

    public async Task<Result<CachedLyrics?>> ReadAsync(LyricsQuery query, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(query);
        try
        {
            await _gate.WaitAsync(ct).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            return Result.Cancelled<CachedLyrics?>();
        }

        try
        {
            var file = new FileInfo(PathOf(query));
            if (!file.Exists || file.Length > MaxBytes)
                return Result.Success<CachedLyrics?>(null);
            var entry = JsonSerializer.Deserialize<Entry>(await File.ReadAllTextAsync(file.FullName, ct).ConfigureAwait(false));
            if (entry is null || !SameRecording(entry.Seconds, query.Duration))
                return Result.Success<CachedLyrics?>(null);
            if (entry.Lines is not { Count: > 0 } lines)
            {
                var age = _time.GetUtcNow().UtcDateTime - file.LastWriteTimeUtc;
                return Result.Success(age < NoneIsValidFor ? new CachedLyrics(null) : null);
            }

            return Result.Success<CachedLyrics?>(new CachedLyrics(new SongLyrics(
                [.. lines.Select(line => new LyricLine(TimeSpan.FromMilliseconds(Math.Clamp(line.Ms, 0, 86_400_000)), line.Text ?? string.Empty))], entry.Timed)));
        }
        catch (JsonException)
        {
            return Result.Success<CachedLyrics?>(null); // damaged: asked again and written anew
        }
        catch (OperationCanceledException)
        {
            return Result.Cancelled<CachedLyrics?>();
        }
        catch (Exception ex) when (IsExpected(ex))
        {
            return Result.Failure<CachedLyrics?>(new OperationError(ErrorCode.IoFailure, "The kept lyrics could not be read."));
        }
        finally
        {
            _gate.Release();
        }
    }

    public async Task<Result> SaveAsync(LyricsQuery query, SongLyrics? lyrics, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(query);
        try
        {
            await _gate.WaitAsync(ct).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            return Result.Cancelled();
        }

        try
        {
            Directory.CreateDirectory(_folder);
            var entry = new Entry(query.Duration?.TotalSeconds, lyrics?.IsTimed == true, lyrics?.Lines.Select(line => new Line((long)line.At.TotalMilliseconds, line.Text)).ToList());
            var path = PathOf(query);
            var temporary = path + ".tmp";
            await File.WriteAllTextAsync(temporary, JsonSerializer.Serialize(entry), ct).ConfigureAwait(false);
            File.Move(temporary, path, overwrite: true);
            File.SetLastWriteTimeUtc(path, _time.GetUtcNow().UtcDateTime);
            RemoveOldest();
            return Result.Success();
        }
        catch (OperationCanceledException)
        {
            return Result.Cancelled();
        }
        catch (Exception ex) when (IsExpected(ex))
        {
            return Result.Failure(new OperationError(ErrorCode.IoFailure, "The lyrics could not be kept."));
        }
        finally
        {
            _gate.Release();
        }
    }

    public async Task<Result<TimeSpan>> ReadShiftAsync(LyricsQuery query, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(query);
        try
        {
            await _gate.WaitAsync(ct).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            return Result.Cancelled<TimeSpan>();
        }

        try
        {
            var file = new FileInfo(ShiftPathOf(query));
            if (!file.Exists || file.Length > MaxShiftBytes)
                return Result.Success(TimeSpan.Zero);
            var kept = JsonSerializer.Deserialize<Shift>(await File.ReadAllTextAsync(file.FullName, ct).ConfigureAwait(false));
            return Result.Success(kept is not null && SameRecording(kept.Seconds, query.Duration)
                ? LyricsShift.Clamp(TimeSpan.FromMilliseconds(Math.Clamp(kept.Ms, -86_400_000, 86_400_000)))
                : TimeSpan.Zero);
        }
        catch (JsonException)
        {
            return Result.Success(TimeSpan.Zero);
        }
        catch (OperationCanceledException)
        {
            return Result.Cancelled<TimeSpan>();
        }
        catch (Exception ex) when (IsExpected(ex))
        {
            return Result.Failure<TimeSpan>(new OperationError(ErrorCode.IoFailure, "The shift of the lyrics could not be read."));
        }
        finally
        {
            _gate.Release();
        }
    }

    public async Task<Result> SaveShiftAsync(LyricsQuery query, TimeSpan shift, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(query);
        try
        {
            await _gate.WaitAsync(ct).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            return Result.Cancelled();
        }

        try
        {
            var path = ShiftPathOf(query);
            var wanted = LyricsShift.Clamp(shift);
            if (wanted == TimeSpan.Zero)
            {
                File.Delete(path); // nothing happens when it is not there
                return Result.Success();
            }

            Directory.CreateDirectory(_folder);
            var temporary = path + ".tmp";
            await File.WriteAllTextAsync(temporary, JsonSerializer.Serialize(new Shift(query.Duration?.TotalSeconds, (long)wanted.TotalMilliseconds)), ct).ConfigureAwait(false);
            File.Move(temporary, path, overwrite: true);
            File.SetLastWriteTimeUtc(path, _time.GetUtcNow().UtcDateTime);
            RemoveOldest();
            return Result.Success();
        }
        catch (OperationCanceledException)
        {
            return Result.Cancelled();
        }
        catch (DirectoryNotFoundException) when (LyricsShift.Clamp(shift) == TimeSpan.Zero)
        {
            return Result.Success(); // nothing was ever kept
        }
        catch (Exception ex) when (IsExpected(ex))
        {
            return Result.Failure(new OperationError(ErrorCode.IoFailure, "The shift of the lyrics could not be kept."));
        }
        finally
        {
            _gate.Release();
        }
    }

    public async Task<Result> ClearAsync(CancellationToken ct)
    {
        try
        {
            await _gate.WaitAsync(ct).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            return Result.Cancelled();
        }

        try
        {
            foreach (var file in Entries())
                file.Delete();
            return Result.Success();
        }
        catch (Exception ex) when (IsExpected(ex))
        {
            return Result.Failure(new OperationError(ErrorCode.IoFailure, "The kept lyrics could not be removed.", retryable: true));
        }
        finally
        {
            _gate.Release();
        }
    }

    public void Dispose() => _gate.Dispose();

    private void RemoveOldest()
    {
        foreach (var kind in Entries().ToLookup(file => file.Name.Contains(ShiftSuffix, StringComparison.Ordinal)))
        {
            foreach (var file in kind.OrderByDescending(file => file.LastWriteTimeUtc).Skip(MaxEntries))
                file.Delete();
        }
    }

    // Only Lunar's own files: a hash as the name, with .json or the .tmp of a save that was cut off.
    private List<FileInfo> Entries()
    {
        var folder = new DirectoryInfo(_folder);
        return folder.Exists
            ? [.. folder.EnumerateFiles().Where(file => file.Name.Length >= 64 && file.Name[..64].All(char.IsAsciiHexDigit) && (file.Name.EndsWith(".json", StringComparison.Ordinal) || file.Name.EndsWith(".json.tmp", StringComparison.Ordinal)))]
            : [];
    }

    // A length that is known now but was not then (or the other way round) may be another recording: ask again rather than move the wrong lines.
    private static bool SameRecording(double? kept, TimeSpan? wanted) =>
        (kept, wanted) switch
        {
            (null, null) => true,
            ({ } a, { } b) => Math.Abs(a - b.TotalSeconds) <= SameRecordingSeconds,
            _ => false
        };

    private string PathOf(LyricsQuery query) => Path.Combine(_folder, NameOf(query) + ".json");

    private string ShiftPathOf(LyricsQuery query) => Path.Combine(_folder, NameOf(query) + ShiftSuffix + ".json");

    private static string NameOf(LyricsQuery query)
    {
        var key = query.Title.Trim().ToLowerInvariant() + "\u0001" + query.Artist.Trim().ToLowerInvariant();
        return Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(key)));
    }

    private static bool IsExpected(Exception ex) => ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException;
}
