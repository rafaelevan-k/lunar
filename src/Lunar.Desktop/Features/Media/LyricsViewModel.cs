using System.ComponentModel;
using System.Runtime.CompilerServices;
using System.Windows.Input;
using Lunar.Application.Abstractions.Diagnostics;
using Lunar.Application.Lyrics;
using Lunar.Desktop.Resources;
using Lunar.Desktop.Shell;
using Lunar.Domain.Shared;

namespace Lunar.Desktop.Features.MediaControls;

/// <summary>Which face of the lyrics panel is showing.</summary>
public enum LyricsState
{
    /// <summary>The lyrics are looked up.</summary>
    Loading,

    /// <summary>This PC has none, and the user has not allowed asking the internet: the panel explains it and asks.</summary>
    NotAllowed,

    /// <summary>Nobody has lyrics for this song, or the player does not say what it plays.</summary>
    NoneFound,

    /// <summary>The internet could not be asked: the panel says so and offers to try again.</summary>
    Failed,

    /// <summary>Lyrics that follow the song.</summary>
    Timed,

    /// <summary>Lyrics without times, to scroll through.</summary>
    Untimed
}

/// <summary>
/// The lyrics of the song the Media page shows (FE-62, ADR-0046). It follows <see cref="MediaPageViewModel"/>, so it works the same for every
/// player. Nothing is looked up while the panel is closed or not on screen (<see cref="SetOnScreen"/>), and no timer runs then.
///
/// Timed lyrics follow the position the page shows, a seek and a drag included. One timer waits for the next line, so nothing is polled; it
/// does not run while the song is paused. Use on the UI thread.
/// </summary>
public sealed class LyricsViewModel : INotifyPropertyChanged, IDisposable
{
    private const string Component = "Lyrics";

    /// <summary>A line lights up and starts to move this much early, which is how long the move takes: it has arrived when its words begin (ADR-0047).</summary>
    internal static readonly TimeSpan Lead = TimeSpan.FromMilliseconds(300);

    /// <summary>A move takes no more than this part of the time until the next line, so quick lines never pile up.</summary>
    private const double MoveShare = 0.6;

    /// <summary>A position that is corrected by less than this does not take back a line that already lit up.</summary>
    private static readonly TimeSpan Correction = TimeSpan.FromSeconds(1);

    private static readonly TimeSpan ShortestWait = TimeSpan.FromMilliseconds(20);

    private readonly MediaPageViewModel _media;
    private readonly LyricsService _service;
    private readonly Action<Action> _post;
    private readonly IDiagnosticLog? _log;
    private readonly string _onlineName;
    private readonly CancellationTokenSource _lifetime = new();
    private IOneShotTimer? _timer;
    private SongLyrics? _song;
    private LyricsQuery? _asked;
    private bool _hasAsked;
    private int _generation;
    private bool _isOpen;
    private bool _onScreen;
    private bool _disposed;
    private LyricsState _state = LyricsState.Loading;
    private IReadOnlyList<LyricsLine> _lines = [];
    private int _sungIndex = -1;
    private string? _consentError;
    private TimeSpan _shift;
    private bool _isTimingOpen;
    private Task _kept = Task.CompletedTask;

    /// <param name="media">The page whose song this is.</param>
    /// <param name="service">Finds the lyrics.</param>
    /// <param name="onlineName">What the service on the internet is called, for the explanation.</param>
    /// <param name="post">Runs work on the UI thread.</param>
    /// <param name="log">Receives faults, never what is playing.</param>
    public LyricsViewModel(MediaPageViewModel media, LyricsService service, string onlineName, Action<Action> post, IDiagnosticLog? log = null)
        : this(media, service, onlineName, post, log, timer: null)
    {
    }

    internal LyricsViewModel(
        MediaPageViewModel media,
        LyricsService service,
        string onlineName,
        Action<Action> post,
        IDiagnosticLog? log,
        IOneShotTimer? timer)
    {
        ArgumentNullException.ThrowIfNull(media);
        ArgumentNullException.ThrowIfNull(service);
        ArgumentException.ThrowIfNullOrWhiteSpace(onlineName);
        ArgumentNullException.ThrowIfNull(post);
        _media = media;
        _service = service;
        _onlineName = onlineName;
        _post = post;
        _log = log;
        _timer = timer;
        ToggleCommand = new RelayCommand(() => IsOpen = !IsOpen);
        NotNowCommand = new RelayCommand(() => IsOpen = false);
        RetryCommand = new RelayCommand(Reload);
        ToggleTimingCommand = new RelayCommand(() => IsTimingOpen = !IsTimingOpen);
        EarlierCommand = new RelayCommand(() => ShiftTo(_shift + LyricsShift.Step));
        LaterCommand = new RelayCommand(() => ShiftTo(_shift - LyricsShift.Step));
        ResetShiftCommand = new RelayCommand(() => ShiftTo(TimeSpan.Zero));
        AllowCommand = new AsyncRelayCommand(AllowAsync, null, OnFault, _lifetime.Token);
        _media.PropertyChanged += OnMediaChanged;
        _service.AllowedChanged += OnAllowedChanged;
    }

    public event PropertyChangedEventHandler? PropertyChanged;

    /// <summary>The page this belongs to: the panel takes its play button and its title from there.</summary>
    public MediaPageViewModel Media => _media;

    /// <summary>The user wants to see the lyrics. It stays so when the song changes or the island closes.</summary>
    public bool IsOpen
    {
        get => _isOpen;
        private set
        {
            if (_disposed || !Set(ref _isOpen, value))
                return;
            if (value)
                ConsentError = null;
            Refresh();
        }
    }

    public LyricsState State
    {
        get => _state;
        private set
        {
            if (!Set(ref _state, value))
                return;
            OnChanged(nameof(IsLoading));
            OnChanged(nameof(IsNotAllowed));
            OnChanged(nameof(IsNoneFound));
            OnChanged(nameof(IsFailed));
            OnChanged(nameof(HasLines));
            OnChanged(nameof(IsTimed));
            OnChanged(nameof(IsTimingShown));
        }
    }

    public bool IsLoading => _state == LyricsState.Loading;

    public bool IsNotAllowed => _state == LyricsState.NotAllowed;

    public bool IsNoneFound => _state == LyricsState.NoneFound;

    public bool IsFailed => _state == LyricsState.Failed;

    public bool HasLines => _state is LyricsState.Timed or LyricsState.Untimed;

    public bool IsTimed => _state == LyricsState.Timed;

    /// <summary>The lines; empty unless <see cref="HasLines"/>.</summary>
    public IReadOnlyList<LyricsLine> Lines
    {
        get => _lines;
        private set => Set(ref _lines, value);
    }

    /// <summary>The place of the sung line in <see cref="Lines"/>, or -1 before the first one and without times.</summary>
    public int SungIndex
    {
        get => _sungIndex;
        private set
        {
            var previous = _sungIndex;
            if (previous == value)
                return;
            if (previous >= 0 && previous < _lines.Count)
                _lines[previous].IsSung = false;
            if (value >= 0)
                _lines[value].IsSung = true;
            _sungIndex = value;
            OnChanged(nameof(SungIndex));
        }
    }

    /// <summary>How long the sung line may take to reach the middle.</summary>
    internal TimeSpan MoveTime
    {
        get
        {
            if (_song is not { } song || _sungIndex < 0 || _sungIndex + 1 >= song.Lines.Count)
                return Lead;
            var room = (song.Lines[_sungIndex + 1].At - song.Lines[_sungIndex].At) * MoveShare;
            return room < Lead ? room : Lead;
        }
    }

    /// <summary>How much earlier the lines of this song come than their times say, as the user chose it; negative is later (FE-64).</summary>
    public TimeSpan Shift
    {
        get => _shift;
        private set
        {
            if (!Set(ref _shift, value))
                return;
            OnChanged(nameof(ShiftText));
            OnChanged(nameof(IsShifted));
        }
    }

    public bool IsShifted => _shift != TimeSpan.Zero;

    public string ShiftText => !IsShifted
        ? Strings.Get("Lyrics.ShiftNone")
        : Strings.Format(_shift > TimeSpan.Zero ? "Lyrics.ShiftEarlier" : "Lyrics.ShiftLater", Math.Abs(_shift.TotalSeconds));

    /// <summary>The buttons that shift the lines are wanted. They are only there while the lyrics have times: <see cref="IsTimingShown"/>.</summary>
    public bool IsTimingOpen
    {
        get => _isTimingOpen;
        private set
        {
            if (Set(ref _isTimingOpen, value))
                OnChanged(nameof(IsTimingShown));
        }
    }

    public bool IsTimingShown => _isTimingOpen && IsTimed;

    /// <summary>What is looked up where, what is sent and what is kept.</summary>
    public string Explanation => Strings.Format("Lyrics.Explanation", _onlineName);

    /// <summary>Why the permission could not be saved, or null.</summary>
    public string? ConsentError
    {
        get => _consentError;
        private set => Set(ref _consentError, value);
    }

    /// <summary>Opens and closes the panel.</summary>
    public ICommand ToggleCommand { get; }

    /// <summary>Gives the permission to ask the internet, then asks.</summary>
    public ICommand AllowCommand { get; }

    /// <summary>Closes the panel; nothing is sent, and the question comes back the next time it is needed.</summary>
    public ICommand NotNowCommand { get; }

    public ICommand RetryCommand { get; }

    /// <summary>Shows and hides the buttons that shift the lines.</summary>
    public ICommand ToggleTimingCommand { get; }

    /// <summary>The lines come half a second earlier, for this song and from now on.</summary>
    public ICommand EarlierCommand { get; }

    public ICommand LaterCommand { get; }

    public ICommand ResetShiftCommand { get; }

    /// <summary>
    /// Says whether the Media page is what the open island shows. Off screen nothing is looked up and nothing moves; back on screen the panel
    /// catches up. Idempotent.
    /// </summary>
    public void SetOnScreen(bool onScreen)
    {
        if (_disposed || _onScreen == onScreen)
            return;
        _onScreen = onScreen;
        Refresh();
    }

    /// <summary>Moves the song to a line. False when the line has no time or the player cannot seek.</summary>
    public bool SeekTo(LyricsLine line)
    {
        ArgumentNullException.ThrowIfNull(line);
        return !_disposed && IsTimed && line.IsTimed && _media.SeekTo(line.At > _shift ? line.At - _shift : TimeSpan.Zero);
    }

    public void Dispose()
    {
        if (_disposed)
            return;
        _disposed = true;
        _media.PropertyChanged -= OnMediaChanged;
        _service.AllowedChanged -= OnAllowedChanged;
        _timer?.Dispose();
        _timer = null;
        _lifetime.Cancel();
    }

    // ---- what to look up -----------------------------------------------------------------------------------------------

    private bool IsShown => _isOpen && _onScreen && _media.HasSession;

    private void OnMediaChanged(object? sender, PropertyChangedEventArgs e)
    {
        switch (e.PropertyName)
        {
            case nameof(MediaPageViewModel.Active):
                Refresh();
                break;
            case nameof(MediaPageViewModel.TimelineLabel): // raised with every position: each second, after a seek, and during a drag
            case nameof(MediaPageViewModel.IsPlaying):
                Follow();
                break;
        }
    }

    // The permission decides what a lookup may find, so the answer on show may no longer be the right one.
    private void OnAllowedChanged(object? sender, EventArgs e) =>
        _post(() =>
        {
            if (_disposed)
                return;
            _hasAsked = false;
            Refresh();
        });

    private void Refresh()
    {
        if (_disposed)
            return;
        if (!IsShown)
        {
            _timer?.Cancel();
            if (_hasAsked && _state == LyricsState.Loading)
            {
                // Nobody waits for it any more; it is asked again when the panel is back.
                _generation++;
                _hasAsked = false;
                _service.Cancel();
            }

            return;
        }

        var query = QueryOf(_media);
        if (_hasAsked && IsSameSong(_asked, query))
            Follow();
        else
            LookUp(query);
    }

    private void Reload()
    {
        _hasAsked = false;
        Refresh();
    }

    private static LyricsQuery? QueryOf(MediaPageViewModel media) =>
        media.Active is { } active ? LyricsQueryCleaner.Create(active.Title, active.Artist, album: null, active.Duration) : null;

    // Some players report the length a moment later. Lyrics that already move stay; otherwise the length may find the right times.
    private bool IsSameSong(LyricsQuery? asked, LyricsQuery? now) =>
        asked == now || (IsTimed && asked is not null && now is not null && asked with { Duration = now.Duration } == now);

    private void LookUp(LyricsQuery? query)
    {
        _asked = query;
        _hasAsked = true;
        var generation = ++_generation;
        ShowNothing();
        if (query is null)
        {
            _service.Cancel();
            State = LyricsState.NoneFound;
            return;
        }

        State = LyricsState.Loading;
        // One short-lived command per lookup: it keeps the async entry point guarded, and the service cancels the lookup before it.
        new AsyncRelayCommand(ct => FindAsync(query, generation, ct), null, OnFault, _lifetime.Token).Execute(null);
    }

    private async Task FindAsync(LyricsQuery query, int generation, CancellationToken ct)
    {
        var result = await _service.FindAsync(query, ct).ConfigureAwait(false);
        if (result.IsCancelled)
            return;
        var shift = result is { IsSuccess: true, Value.Lyrics.IsTimed: true } ? await _service.ShiftOfAsync(query, ct).ConfigureAwait(false) : TimeSpan.Zero;
        _post(() => Show(generation, result, shift));
    }

    private void Show(int generation, Result<LyricsAnswer> result, TimeSpan shift)
    {
        // The song changed, or the panel was closed: this answer is about the past.
        if (_disposed || generation != _generation)
            return;

        if (result.IsFailure)
        {
            State = LyricsState.Failed;
            return;
        }

        switch (result.Value)
        {
            case { Outcome: LyricsOutcome.Found, Lyrics: { } song }:
                _song = song;
                Shift = shift;
                Lines = [.. song.Lines.Select(line => new LyricsLine(line, song.IsTimed))];
                State = song.IsTimed ? LyricsState.Timed : LyricsState.Untimed;
                Follow();
                break;
            case { Outcome: LyricsOutcome.NotAllowed }:
                State = LyricsState.NotAllowed;
                break;
            default:
                State = LyricsState.NoneFound;
                break;
        }
    }

    private void ShowNothing()
    {
        _timer?.Cancel();
        SungIndex = -1;
        _song = null;
        Shift = TimeSpan.Zero;
        Lines = [];
    }

    private async Task AllowAsync(CancellationToken ct)
    {
        _post(() => ConsentError = null);
        var result = await _service.AllowAsync(ct).ConfigureAwait(false);
        // When it is saved the service says so, and the lookup starts from there.
        if (result.IsFailure && !result.IsCancelled)
            _post(() => ConsentError = Strings.Get("Lyrics.NotSaved"));
    }

    // ---- lyrics whose times are off ------------------------------------------------------------------------------------

    private void ShiftTo(TimeSpan shift)
    {
        shift = LyricsShift.Clamp(shift);
        if (_disposed || !IsTimed || _asked is not { } query || shift == _shift)
            return;
        Shift = shift;
        Follow(exact: true);

        // Kept one after the other, so the last press is the one that stays.
        var kept = _kept = KeepAsync(_kept, query, shift);
        new AsyncRelayCommand(_ => kept, null, OnFault, _lifetime.Token).Execute(null);
    }

    private async Task KeepAsync(Task before, LyricsQuery query, TimeSpan shift)
    {
        await before.ConfigureAwait(false);
        var result = await _service.KeepShiftAsync(query, shift, CancellationToken.None).ConfigureAwait(false);
        if (result.IsFailure) // it works for now, and is forgotten with the song
            _log?.Write(new DiagnosticEvent(DiagnosticLevel.Warning, "lyrics.shiftnotkept", Component, "KeepShift", result.Error?.Code ?? ErrorCode.Unexpected));
    }

    // ---- following the song --------------------------------------------------------------------------------------------

    private void Follow() => Follow(exact: false);

    private void Follow(bool exact)
    {
        if (_disposed || !IsShown || !IsTimed || _song is null)
        {
            _timer?.Cancel();
            return;
        }

        if (_media.ShownPosition() is not { } position)
        {
            _timer?.Cancel();
            SungIndex = -1;
            return;
        }

        var at = position + _shift + Lead;
        var index = LyricsTimeline.LineAt(_song.Lines, at);
        if (!exact && _media.IsPlaying && !_media.IsPositionHeld && index == _sungIndex - 1 && _song.Lines[_sungIndex].At - at < Correction)
            index = _sungIndex; // a small correction: the line stays

        SungIndex = index;
        if (!_media.IsPlaying || _media.IsPositionHeld || index + 1 >= _song.Lines.Count)
        {
            _timer?.Cancel(); // nothing moves: no timer runs
            return;
        }

        var wait = _song.Lines[index + 1].At - at;
        _timer ??= new DispatcherOneShotTimer(); // created on first use, on the UI thread that owns the panel
        _timer.Schedule(wait > ShortestWait ? wait : ShortestWait, Follow);
    }

    private void OnFault(Exception ex) =>
        _log?.Write(new DiagnosticEvent(DiagnosticLevel.Error, "lyrics.panelfault", Component, "Command", ErrorCode.Unexpected, ExceptionType: ex.GetType()));

    private bool Set<T>(ref T field, T value, [CallerMemberName] string? name = null)
    {
        if (EqualityComparer<T>.Default.Equals(field, value))
            return false;
        field = value;
        OnChanged(name);
        return true;
    }

    private void OnChanged(string? name) => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
}
