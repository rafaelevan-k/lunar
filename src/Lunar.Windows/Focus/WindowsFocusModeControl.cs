using System.Runtime.InteropServices;
using Lunar.Application.Abstractions.System;
using Lunar.Domain.Shared;

namespace Lunar.Windows.Focus;

/// <summary>
/// Do Not Disturb through the Windows shell (ADR-0023). "On" is reported only after Windows itself announces the new profile; the profile the shell hands
/// back is not enough on its own, because it is only what was stored. The announcement lags by a second or more, so it is waited for, within a limit.
/// A change that follows another one at once is lost: the shell takes it, hands it back, and some 40 ms later puts the earlier one in its place (measured on
/// build 26300). So every change is followed until it stays, and the next one only begins then.
/// </summary>
public sealed class WindowsFocusModeControl : IFocusModeControl
{
    internal const string Off = "Microsoft.QuietHoursProfile.Unrestricted";
    internal const string AlarmsOnly = "Microsoft.QuietHoursProfile.AlarmsOnly";
    private const string ProfilePrefix = "Microsoft.QuietHoursProfile.";
    private const int AnnouncedAlarmsOnly = 2;
    private const int ClassNotRegistered = unchecked((int)0x80040154);
    private const int NoInterface = unchecked((int)0x80004002);
    private const int NotImplemented = unchecked((int)0x80004001);
    private const int AccessDenied = unchecked((int)0x80070005);
    private const int LooksAfterARestore = 14; // about two seconds: closing Lunar waits for it
    private const int WritesAtMost = 4;
    private static readonly TimeSpan CallLimit = TimeSpan.FromSeconds(10);

    private readonly SemaphoreSlim _gate = new(1, 1);
    private readonly IQuietHoursBackend _backend;
    private readonly int _confirmAttempts;
    private readonly TimeSpan _confirmDelay;

    public WindowsFocusModeControl()
        : this(new ComQuietHoursBackend(), confirmAttempts: 34, confirmDelay: TimeSpan.FromMilliseconds(150))
    {
    }

    internal WindowsFocusModeControl(IQuietHoursBackend backend, int confirmAttempts, TimeSpan confirmDelay)
    {
        _backend = backend;
        _confirmAttempts = confirmAttempts;
        _confirmDelay = confirmDelay;
    }

    public Task<Result<FocusModeState>> ReadAsync(CancellationToken ct) => Guarded(() =>
    {
        var profile = _backend.GetProfile();
        return Task.FromResult(Result.Success(new FocusModeState(profile != Off, profile)));
    }, ct);

    public async Task<Result> TurnOnAsync(CancellationToken ct)
    {
        var outcome = await Guarded(async () =>
        {
            var earlier = _backend.GetProfile();
            if (earlier != AlarmsOnly)
                _backend.SetProfile(AlarmsOnly);
            try
            {
                if (await StaysAsync(AlarmsOnly, _confirmAttempts, ct).ConfigureAwait(false))
                    return Result.Success(true);
            }
            catch (OperationCanceledException)
            {
                _backend.SetProfile(earlier); // a cancelled request leaves nothing switched on behind it
                throw;
            }

            _backend.SetProfile(earlier);
            await StaysAsync(earlier, LooksAfterARestore, CancellationToken.None).ConfigureAwait(false);
            return Result.Failure<bool>(new OperationError(ErrorCode.Timeout, "Windows did not confirm Do Not Disturb."));
        }, ct).ConfigureAwait(false);
        return outcome.IsSuccess ? Result.Success() : Result.Failure(outcome.Error!);
    }

    public async Task<Result> RestoreAsync(string restoreToken, CancellationToken ct)
    {
        if (string.IsNullOrEmpty(restoreToken) || !restoreToken.StartsWith(ProfilePrefix, StringComparison.Ordinal))
            return Result.Failure(new OperationError(ErrorCode.InvalidInput, "That is not a Do Not Disturb state."));

        var outcome = await Guarded(async () =>
        {
            _backend.SetProfile(restoreToken);
            // Without an announcement what was stored has to do: there is nothing more to put back.
            return await StaysAsync(restoreToken, LooksAfterARestore, ct).ConfigureAwait(false) || _backend.GetProfile() == restoreToken
                ? Result.Success(true)
                : Result.Failure<bool>(new OperationError(ErrorCode.Timeout, "Windows did not confirm Do Not Disturb."));
        }, ct).ConfigureAwait(false);
        return outcome.IsSuccess ? Result.Success() : Result.Failure(outcome.Error!);
    }

    internal static OperationError ErrorFor(int hresult) => hresult switch
    {
        ClassNotRegistered or NoInterface or NotImplemented => new OperationError(ErrorCode.Unsupported, "This version of Windows does not let apps turn on Do Not Disturb."),
        AccessDenied => new OperationError(ErrorCode.AccessDenied, "Windows refused to change Do Not Disturb."),
        _ => new OperationError(ErrorCode.Unexpected, "Do Not Disturb could not be changed.", retryable: true)
    };

    // The profile was just written. True once it is stored and announced twice in a row; written again when the shell went back to another one.
    private async Task<bool> StaysAsync(string profile, int looks, CancellationToken ct)
    {
        var writes = 1;
        var before = false;
        for (var look = 0; look <= looks; look++)
        {
            if (look > 0)
                await Task.Delay(_confirmDelay, ct).ConfigureAwait(false);
            var stored = _backend.GetProfile() == profile;
            var there = stored && _backend.ReadAnnouncedProfile() == AnnouncementOf(profile);
            if (there && before)
                return true;
            before = there;
            if (!stored && writes++ < WritesAtMost)
                _backend.SetProfile(profile);
        }

        return false;
    }

    private static int AnnouncementOf(string profile) => profile switch
    {
        Off => 0,
        AlarmsOnly => AnnouncedAlarmsOnly,
        _ => 1 // priority only, the one other profile there is
    };

    private async Task<Result<T>> Guarded<T>(Func<Task<Result<T>>> action, CancellationToken ct)
    {
        try
        {
            await _gate.WaitAsync(ct).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            return Result.Cancelled<T>();
        }

        try
        {
            // A stuck shell must not hold the caller; the limit is above the longest confirmation.
            return await Task.Run(action, ct).WaitAsync(CallLimit, ct).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            return Result.Cancelled<T>();
        }
        catch (TimeoutException)
        {
            return Result.Failure<T>(new OperationError(ErrorCode.Timeout, "Windows did not answer about Do Not Disturb."));
        }
        catch (COMException ex)
        {
            return Result.Failure<T>(ErrorFor(ex.HResult));
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or InvalidCastException)
        {
            return Result.Failure<T>(ex is UnauthorizedAccessException ? ErrorFor(AccessDenied) : ErrorFor(NoInterface));
        }
        finally
        {
            _gate.Release();
        }
    }
}
