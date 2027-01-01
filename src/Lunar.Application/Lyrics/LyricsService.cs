using Lunar.Application.Abstractions.Diagnostics;
using Lunar.Application.Abstractions.Media;
using Lunar.Application.Settings;
using Lunar.Domain.Shared;

namespace Lunar.Application.Lyrics;

/// <summary>
/// Finds the lyrics of a song (ADR-0046). This PC is always asked first and needs no permission. The internet is asked only when this PC has
/// none and the user allowed it (<c>Media.LyricsAllowed</c>). One lookup runs at a time: a new one cancels the old one, because the song changed.
/// The last answers are kept in memory. Titles, artists and lyrics are never logged.
///
/// When the permission is taken back, a running question to the internet is cancelled and what came from there is dropped from memory; what came
/// from this PC stays. Safe to use from any thread.
/// </summary>
public sealed class LyricsService : IDisposable
{
    /// <summary>How many answers are kept in memory.</summary>
    public const int MaxKept = 20;

    private const string Component = "Lyrics";

    private readonly ILyricsSource _local;
    private readonly ILyricsSource _online;
    private readonly SettingsService _settings;
    private readonly ILyricsShifts? _shifts;
    private readonly IDiagnosticLog? _log;
    private readonly Lock _gate = new();
    private readonly List<Kept> _kept = []; // the newest last
    private CancellationTokenSource? _running;
    private bool _askingOnline;
    private int _epoch; // changes when answers were dropped, so a lookup that began before does not put one back
    private bool _disposed;

    public LyricsService(ILyricsSource local, ILyricsSource online, SettingsService settings, IDiagnosticLog? log = null, ILyricsShifts? shifts = null)
    {
        ArgumentNullException.ThrowIfNull(local);
        ArgumentNullException.ThrowIfNull(online);
        ArgumentNullException.ThrowIfNull(settings);
        _local = local;
        _online = online;
        _settings = settings;
        _log = log;
        _shifts = shifts;
        _settings.Changed += OnSettingsChanged;
    }

    /// <summary>The permission was given or taken back. Raised on the thread that saved the settings.</summary>
    public event EventHandler? AllowedChanged;

    /// <summary>True when the user allowed asking the internet.</summary>
    public bool IsAllowed => _settings.Current.Media.LyricsAllowed;

    /// <summary>Remembers the user's permission.</summary>
    public Task<Result> AllowAsync(CancellationToken ct) =>
        _settings.UpdateAsync(s => s with { Media = s.Media with { LyricsAllowed = true } }, ct);

    /// <summary>
    /// Looks up one song and cancels the lookup that was running. A failure means that the internet could not be asked; trying again may help.
    /// </summary>
    public async Task<Result<LyricsAnswer>> FindAsync(LyricsQuery query, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(query);
        CancellationTokenSource own;
        int epoch;
        lock (_gate)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            _running?.Cancel();
            _running = null;
            _askingOnline = false;
            if (ct.IsCancellationRequested)
                return Result.Cancelled<LyricsAnswer>();
            if (Recall(query) is { } kept)
                return Result.Success(Answer(kept.Lyrics));
            _running = own = CancellationTokenSource.CreateLinkedTokenSource(ct);
            epoch = _epoch;
        }

        try
        {
            return await LookUpAsync(query, epoch, own).ConfigureAwait(false);
        }
        finally
        {
            lock (_gate)
            {
                if (ReferenceEquals(_running, own))
                {
                    _running = null;
                    _askingOnline = false;
                }
            }

            own.Dispose();
        }
    }

    /// <summary>The shift in time the user chose for this song; zero when there is none or it cannot be read.</summary>
    public async Task<TimeSpan> ShiftOfAsync(LyricsQuery query, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(query);
        if (_shifts is null)
            return TimeSpan.Zero;
        var kept = await _shifts.ReadShiftAsync(query, ct).ConfigureAwait(false);
        return kept.IsSuccess ? LyricsShift.Clamp(kept.Value) : TimeSpan.Zero;
    }

    /// <summary>Remembers the shift of this song, kept within <see cref="LyricsShift.Limit"/>; zero forgets it.</summary>
    public Task<Result> KeepShiftAsync(LyricsQuery query, TimeSpan shift, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(query);
        return _shifts is null ? Task.FromResult(Result.Success()) : _shifts.SaveShiftAsync(query, LyricsShift.Clamp(shift), ct);
    }

    /// <summary>Stops the running lookup, if any: nobody waits for it any more.</summary>
    public void Cancel()
    {
        lock (_gate)
            _running?.Cancel();
    }

    /// <summary>Drops every answer kept in memory.</summary>
    public void Forget()
    {
        lock (_gate)
        {
            _kept.Clear();
            _epoch++;
        }
    }

    public void Dispose()
    {
        _settings.Changed -= OnSettingsChanged;
        lock (_gate)
        {
            if (_disposed)
                return;
            _disposed = true;
            _running?.Cancel();
            _kept.Clear();
            _epoch++;
        }
    }

    private async Task<Result<LyricsAnswer>> LookUpAsync(LyricsQuery query, int epoch, CancellationTokenSource own)
    {
        var local = await AskAsync(_local, query, own.Token).ConfigureAwait(false);
        if (own.IsCancellationRequested)
            return Result.Cancelled<LyricsAnswer>();
        if (local.IsSuccess && Usable(local.Value) is { } here)
        {
            Keep(query, here, fromInternet: false, epoch);
            return Result.Success(Answer(here));
        }

        // Nothing here, or this PC could not be searched: the internet, when it may be asked.
        lock (_gate)
        {
            if (!IsAllowed)
                return Result.Success(new LyricsAnswer(LyricsOutcome.NotAllowed, null));
            if (own.IsCancellationRequested)
                return Result.Cancelled<LyricsAnswer>();
            _askingOnline = true;
        }

        var online = await AskAsync(_online, query, own.Token).ConfigureAwait(false);
        if (own.IsCancellationRequested || online.IsCancelled)
            return Result.Cancelled<LyricsAnswer>();
        if (online.IsFailure)
            return Result.Failure<LyricsAnswer>(online.Error!);
        var found = Usable(online.Value);
        Keep(query, found, fromInternet: true, epoch);
        return Result.Success(Answer(found));
    }

    private async Task<Result<SongLyrics?>> AskAsync(ILyricsSource source, LyricsQuery query, CancellationToken ct)
    {
        try
        {
            return await source.FindAsync(query, ct).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            return Result.Cancelled<SongLyrics?>();
        }
        catch (Exception ex)
        {
            _log?.Write(new DiagnosticEvent(DiagnosticLevel.Error, "lyrics.fault", Component, "Find", ErrorCode.Unexpected, ExceptionType: ex.GetType()));
            return Result.Failure<SongLyrics?>(new OperationError(ErrorCode.Unexpected, "The lyrics could not be looked up.", retryable: true));
        }
    }

    private static SongLyrics? Usable(SongLyrics? lyrics) => lyrics is { Lines.Count: > 0 } ? lyrics : null;

    private static LyricsAnswer Answer(SongLyrics? lyrics) =>
        new(lyrics is null ? LyricsOutcome.NoneFound : LyricsOutcome.Found, lyrics);

    // Under the gate. An answer that is used again counts as new.
    private Kept? Recall(LyricsQuery query)
    {
        var index = _kept.FindIndex(k => k.Query == query);
        if (index < 0)
            return null;
        var kept = _kept[index];
        _kept.RemoveAt(index);
        _kept.Add(kept);
        return kept;
    }

    private void Keep(LyricsQuery query, SongLyrics? lyrics, bool fromInternet, int epoch)
    {
        lock (_gate)
        {
            if (_disposed || epoch != _epoch)
                return;
            _kept.RemoveAll(k => k.Query == query);
            _kept.Add(new Kept(query, lyrics, fromInternet));
            if (_kept.Count > MaxKept)
                _kept.RemoveAt(0);
        }
    }

    private void OnSettingsChanged(object? sender, SettingsChangedEventArgs e)
    {
        if (e.Previous.Media.LyricsAllowed == e.Current.Media.LyricsAllowed)
            return;
        if (!e.Current.Media.LyricsAllowed)
        {
            lock (_gate)
            {
                _kept.RemoveAll(k => k.FromInternet);
                _epoch++;
                if (_askingOnline)
                    _running?.Cancel();
            }
        }

        AllowedChanged?.Invoke(this, EventArgs.Empty);
    }

    private sealed record Kept(LyricsQuery Query, SongLyrics? Lyrics, bool FromInternet);
}
