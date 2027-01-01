using Lunar.Application.Abstractions.Diagnostics;
using Lunar.Application.Abstractions.System;
using Lunar.Application.Focus;
using Lunar.Domain.Focus;
using Lunar.Domain.Shared;

namespace Lunar.Application.Notifications;

/// <summary>
/// Keeps Windows' own banners away while the island shows the notifications (ADR-0045), by holding Do Not Disturb on and putting back what was there.
///
/// Who owns Do Not Disturb:
/// - One that is on already belongs to the user (or to a focus session) and is left alone. When it goes off, Lunar takes it.
/// - While a focus session runs nothing is changed here, because <see cref="PomodoroService"/> may rely on it: taking it and letting it go both wait until
///   the session pauses or ends. The session puts its own change back before it says so.
/// - A change made by hand stands. Turned off by hand, it stays off until <see cref="SetEnabledAsync"/> turns the hold off and on again.
/// - A marker of its own on disk repairs an unexpected stop at the next start.
///
/// Calls are serialized and never throw; what fails is logged with a code.
/// </summary>
public sealed class BannerHold : IDisposable
{
    private const string Component = "BannerHold";

    private readonly SemaphoreSlim _gate = new(1, 1);
    private readonly Lock _pendingLock = new();
    private readonly IFocusModeControl _focus;
    private readonly IFocusSessionMarker _marker;
    private readonly PomodoroService _pomodoro;
    private readonly IDiagnosticLog? _log;
    private readonly IDisposable _subscription;
    private Task _pending = Task.CompletedTask; // under _pendingLock
    private bool _closed; // under _pendingLock

    // Under the gate.
    private bool _wanted;
    private bool _holding;
    private bool _leaveAlone; // turned off by hand, or Windows refused
    private bool _contested; // a session began while Lunar turned it on here: both may believe that they did
    private string? _restoreToken;
    private string? _heldToken;

    public BannerHold(IFocusModeControl focus, IFocusSessionMarker marker, PomodoroService pomodoro, IDiagnosticLog? log = null)
    {
        ArgumentNullException.ThrowIfNull(focus);
        ArgumentNullException.ThrowIfNull(marker);
        ArgumentNullException.ThrowIfNull(pomodoro);
        _focus = focus;
        _marker = marker;
        _pomodoro = pomodoro;
        _log = log;
        _subscription = pomodoro.Changes.Subscribe(new SessionObserver(this));
    }

    private bool SessionRuns => _pomodoro.Current.Phase == PomodoroPhase.Running;

    /// <summary>Puts back a Do Not Disturb that an unexpected stop left on. Call once at start-up, after the focus timer's own repair.</summary>
    public async Task<Result> RecoverAsync(CancellationToken ct)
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
            if (_holding)
                return Result.Success(); // the marker is this run's own

            var marker = await _marker.ReadAsync(ct).ConfigureAwait(false);
            if (marker.IsFailure)
                return Result.Failure(marker.Error!);
            if (marker.Value is null)
                return Result.Success();

            var restored = await _focus.RestoreAsync(marker.Value, ct).ConfigureAwait(false);
            if (restored.IsFailure && restored.Error!.Code != ErrorCode.InvalidInput)
            {
                Log(DiagnosticLevel.Warning, "banners.recover.failed", "Recover", restored.Error.Code);
                return restored; // the marker stays, so the next start tries again
            }

            Log(DiagnosticLevel.Information, "banners.recovered", "Recover");
            return await _marker.ClearAsync(ct).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            return Result.Cancelled();
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            Log(DiagnosticLevel.Error, "banners.recover.failed", "Recover", ErrorCode.Unexpected, ex.GetType());
            return Result.Failure(new OperationError(ErrorCode.Unexpected, "Do Not Disturb could not be put back."));
        }
        finally
        {
            _gate.Release();
        }
    }

    /// <summary>Holds the banners back, or lets them go again. Harmless when nothing changes.</summary>
    public async Task SetEnabledAsync(bool enabled)
    {
        if (IsClosed())
            return;
        await _gate.WaitAsync().ConfigureAwait(false);
        try
        {
            if (_wanted == enabled || IsClosed())
                return;
            _wanted = enabled;
            _leaveAlone = false;
            await SettleAsync().ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            Log(DiagnosticLevel.Error, "banners.hold.crashed", "SetEnabled", ErrorCode.Unexpected, ex.GetType());
        }
        finally
        {
            _gate.Release();
        }
    }

    /// <summary>
    /// Whether the user wants no notifications now: a focus session runs (not paused), or a Do Not Disturb is on that is not Lunar's. False when that
    /// cannot be read, or when the wait is cancelled.
    /// </summary>
    public async Task<bool> WantsSilenceAsync(CancellationToken ct)
    {
        if (SessionRuns)
            return true;

        try
        {
            await _gate.WaitAsync(ct).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            return false;
        }

        try
        {
            return await SettleAsync().ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            Log(DiagnosticLevel.Error, "banners.hold.crashed", "WantsSilence", ErrorCode.Unexpected, ex.GetType());
            return false;
        }
        finally
        {
            _gate.Release();
        }
    }

    /// <summary>Lunar is closing: what was there is put back, and nothing is held from here on. Call it after the focus timer's own shutdown.</summary>
    public async Task ShutdownAsync()
    {
        Task pending;
        lock (_pendingLock)
        {
            _closed = true;
            pending = _pending;
        }

        _subscription.Dispose();
        await pending.ConfigureAwait(false); // never fails: see AfterSessionAsync
        await _gate.WaitAsync().ConfigureAwait(false);
        try
        {
            _wanted = false;
            if (!_holding)
                return;
            var now = await _focus.ReadAsync(CancellationToken.None).ConfigureAwait(false);
            if (now.IsSuccess && ChangedByHand(now.Value))
                await DropAsync().ConfigureAwait(false);
            else
                await PutBackAsync().ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            Log(DiagnosticLevel.Error, "banners.hold.crashed", "Shutdown", ErrorCode.Unexpected, ex.GetType());
        }
        finally
        {
            _gate.Release();
        }
    }

    /// <summary>Stops listening. Putting Do Not Disturb back takes a while, so it is <see cref="ShutdownAsync"/>'s work.</summary>
    public void Dispose()
    {
        lock (_pendingLock)
            _closed = true;
        _subscription.Dispose();
    }

    private bool IsClosed()
    {
        lock (_pendingLock)
            return _closed;
    }

    // Called by the focus timer while it holds its own lock, so the work goes to the thread pool.
    private void OnSession(PomodoroSnapshot snapshot)
    {
        if (snapshot.Phase == PomodoroPhase.Running)
            return;
        lock (_pendingLock)
        {
            if (!_closed)
                _pending = _pending.ContinueWith(_ => AfterSessionAsync(), TaskScheduler.Default).Unwrap();
        }
    }

    private async Task AfterSessionAsync()
    {
        await _gate.WaitAsync().ConfigureAwait(false);
        try
        {
            if ((_wanted || _holding) && !IsClosed())
                await SettleAsync().ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            Log(DiagnosticLevel.Error, "banners.hold.crashed", "AfterSession", ErrorCode.Unexpected, ex.GetType());
        }
        finally
        {
            _gate.Release();
        }
    }

    // Under the gate. Brings Do Not Disturb to what is wanted; true when the user wants silence.
    private async Task<bool> SettleAsync()
    {
        if (SessionRuns)
            return true;

        var read = await _focus.ReadAsync(CancellationToken.None).ConfigureAwait(false);
        if (read.IsFailure)
        {
            Log(DiagnosticLevel.Warning, "banners.read.failed", "Settle", read.Error!.Code);
            return false;
        }

        var now = read.Value;
        var contested = _contested;
        _contested = false;
        if (_holding && ChangedByHand(now))
        {
            // After a contested start the session put "off" back, not the user; then it is taken again below.
            _leaveAlone |= !now.IsOn && !contested;
            await DropAsync().ConfigureAwait(false);
        }
        else if (_holding)
        {
            _heldToken ??= now.RestoreToken;
        }

        if (_holding)
        {
            if (!_wanted)
                await LetGoAsync().ConfigureAwait(false);
            return false;
        }

        if (now.IsOn)
            return true;
        if (_wanted && !_leaveAlone && !IsClosed() && !SessionRuns)
            await TakeAsync(now.RestoreToken).ConfigureAwait(false);
        return SessionRuns;
    }

    // What Lunar turned on is always an "on" profile, so "off" is a change even when that profile could not be read.
    private bool ChangedByHand(FocusModeState now) => !now.IsOn || (_heldToken is not null && now.RestoreToken != _heldToken);

    private async Task TakeAsync(string restoreToken)
    {
        // The marker goes first: if Lunar stops right after turning it on, the next start can still put it back.
        var marked = await _marker.SaveAsync(restoreToken, CancellationToken.None).ConfigureAwait(false);
        if (marked.IsFailure)
        {
            Refused(marked.Error!);
            return;
        }

        var on = await _focus.TurnOnAsync(CancellationToken.None).ConfigureAwait(false);
        if (on.IsFailure)
        {
            await ClearMarkerAsync().ConfigureAwait(false);
            Refused(on.Error!);
            return;
        }

        _holding = true;
        _restoreToken = restoreToken;
        var now = await _focus.ReadAsync(CancellationToken.None).ConfigureAwait(false);
        _heldToken = now.IsSuccess && now.Value.IsOn ? now.Value.RestoreToken : null;
        _contested = SessionRuns;
        Log(DiagnosticLevel.Information, "banners.held", "Hold");
    }

    private void Refused(OperationError error)
    {
        _leaveAlone = true; // not again for every notification
        Log(DiagnosticLevel.Warning, "banners.hold.unavailable", "Hold", error.Code);
    }

    private async Task LetGoAsync()
    {
        var original = _restoreToken;
        if (!await PutBackAsync().ConfigureAwait(false) || original is null)
            return;

        // A session that began meanwhile may have found Do Not Disturb on and now relies on it: hold it until that session ends.
        if (SessionRuns && _pomodoro.Current.FocusStatus is FocusModeStatus.AlreadyOn or FocusModeStatus.TurningOn)
            await TakeAsync(original).ConfigureAwait(false);
    }

    private async Task<bool> PutBackAsync()
    {
        if (_restoreToken is { } original)
        {
            var restored = await _focus.RestoreAsync(original, CancellationToken.None).ConfigureAwait(false);
            if (restored.IsFailure)
            {
                // Still held: a later call tries again, and the marker stays for the next start.
                Log(DiagnosticLevel.Warning, "banners.restore.failed", "LetGo", restored.Error!.Code);
                return false;
            }
        }

        Log(DiagnosticLevel.Information, "banners.released", "LetGo");
        await DropAsync().ConfigureAwait(false);
        return true;
    }

    // It is no longer Lunar's.
    private async Task DropAsync()
    {
        _holding = false;
        _restoreToken = null;
        _heldToken = null;
        await ClearMarkerAsync().ConfigureAwait(false);
    }

    private async Task ClearMarkerAsync()
    {
        var cleared = await _marker.ClearAsync(CancellationToken.None).ConfigureAwait(false);
        if (cleared.IsFailure)
            Log(DiagnosticLevel.Warning, "banners.marker.failed", "Clear", cleared.Error!.Code);
    }

    private void Log(DiagnosticLevel level, string eventId, string operation, ErrorCode? error = null, Type? exception = null) =>
        _log?.Write(new DiagnosticEvent(level, eventId, Component, operation, error, ExceptionType: exception));

    private sealed class SessionObserver(BannerHold owner) : IObserver<PomodoroSnapshot>
    {
        public void OnNext(PomodoroSnapshot value) => owner.OnSession(value);

        public void OnError(Exception error)
        {
        }

        public void OnCompleted()
        {
        }
    }
}
