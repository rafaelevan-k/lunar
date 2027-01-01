using System.Diagnostics;
using Lunar.Application.Abstractions.Diagnostics;
using Lunar.Application.Abstractions.Settings;
using Lunar.Application.Abstractions.System;
using Lunar.Application.Focus;
using Lunar.Application.Notifications;
using Lunar.Application.Settings;
using Lunar.Application.Settings.Models;
using Lunar.Application.Tests.Fakes;
using Lunar.Domain.Focus;
using Lunar.Domain.Shared;
using Xunit;

namespace Lunar.Application.Tests.Notifications;

// BE-63: who owns Do Not Disturb while Lunar holds Windows' banners back, together with the real focus timer over one replaced Windows.
public sealed class BannerHoldTests : IDisposable
{
    private const string Off = "off";
    private const string Priority = "priority";
    private const string Alarms = "alarms";

    private readonly FakeFocus _focus = new();
    private readonly FakeMarker _marker = new();
    private readonly FakeMarker _sessionMarker = new();
    private readonly FakeLog _log = new();
    private readonly SettingsService _settings = new(new FakeRepository());
    private readonly PomodoroService _pomodoro;
    private readonly BannerHold _hold;
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public BannerHoldTests()
    {
        var clock = new FakeClock(new DateTimeOffset(2027, 1, 1, 9, 0, 0, TimeSpan.FromHours(7)));
        _pomodoro = new PomodoroService(_focus, _sessionMarker, _settings, clock, null, new StillTime());
        _hold = new BannerHold(_focus, _marker, _pomodoro, _log);
    }

    public void Dispose()
    {
        _hold.Dispose();
        _pomodoro.Dispose();
        _settings.Dispose();
    }

    private static async Task Until(Func<bool> condition)
    {
        var clock = Stopwatch.StartNew();
        while (!condition() && clock.Elapsed < TimeSpan.FromSeconds(10))
            await Task.Delay(5, Ct);
        Assert.True(condition());
    }

    [Fact]
    public async Task HoldingTurnsItOnAndLettingGoPutsItBack()
    {
        await _hold.SetEnabledAsync(true);
        Assert.Equal(Alarms, _focus.Profile);
        Assert.Equal(Off, _marker.Token);
        Assert.False(await _hold.WantsSilenceAsync(Ct)); // it is Lunar's own

        await _hold.SetEnabledAsync(true);
        Assert.Equal(1, _focus.TurnOns);

        await _hold.SetEnabledAsync(false);
        Assert.Equal(Off, _focus.Profile);
        Assert.Null(_marker.Token);
        Assert.False(await _hold.WantsSilenceAsync(Ct));
    }

    [Fact]
    public async Task ClosingPutsItBackAndHoldsNothingAgain()
    {
        await _hold.SetEnabledAsync(true);

        await _hold.ShutdownAsync();
        Assert.Equal(Off, _focus.Profile);
        Assert.Null(_marker.Token);

        await _hold.ShutdownAsync();
        await _hold.SetEnabledAsync(true);
        Assert.Equal(1, _focus.TurnOns);
        Assert.Equal(1, _focus.Restores);
    }

    [Fact]
    public async Task OneTheUserHadOnIsLeftAloneAndMeansSilenceUntilItGoesOff()
    {
        _focus.Profile = Priority;

        await _hold.SetEnabledAsync(true);
        Assert.Equal(Priority, _focus.Profile);
        Assert.Null(_marker.Token);
        Assert.True(await _hold.WantsSilenceAsync(Ct));

        _focus.Profile = Off;
        Assert.False(await _hold.WantsSilenceAsync(Ct));
        Assert.Equal(Alarms, _focus.Profile); // free now, so the banners are held back again
        await _hold.ShutdownAsync();
        Assert.Equal(Off, _focus.Profile);
    }

    [Fact]
    public async Task TheUsersOwnIsRespectedWhileNothingIsHeldToo()
    {
        _focus.Profile = Priority;
        Assert.True(await _hold.WantsSilenceAsync(Ct));
        await _hold.ShutdownAsync();
        Assert.Equal(Priority, _focus.Profile);
        Assert.Equal(0, _focus.Restores);
    }

    [Fact]
    public async Task TurnedOffByHandItStaysOffUntilTheSwitchIsUsed()
    {
        await _hold.SetEnabledAsync(true);

        _focus.Profile = Off;
        Assert.False(await _hold.WantsSilenceAsync(Ct));
        Assert.False(await _hold.WantsSilenceAsync(Ct));
        Assert.Equal(Off, _focus.Profile);
        Assert.Null(_marker.Token);
        Assert.Equal(1, _focus.TurnOns);

        await _hold.SetEnabledAsync(false);
        await _hold.SetEnabledAsync(true);
        Assert.Equal(Alarms, _focus.Profile);
    }

    [Fact]
    public async Task ChangedByHandToAnotherProfileItBelongsToTheUser()
    {
        await _hold.SetEnabledAsync(true);

        _focus.Profile = Priority;
        Assert.True(await _hold.WantsSilenceAsync(Ct));
        Assert.Null(_marker.Token);

        await _hold.ShutdownAsync();
        Assert.Equal(Priority, _focus.Profile);
        Assert.Equal(0, _focus.Restores);
    }

    [Fact]
    public async Task AChangeByHandJustBeforeClosingStands()
    {
        await _hold.SetEnabledAsync(true);
        _focus.Profile = Priority;

        await _hold.ShutdownAsync();

        Assert.Equal(Priority, _focus.Profile);
        Assert.Null(_marker.Token);
    }

    [Fact]
    public async Task ASessionDuringAHoldReliesOnIt()
    {
        await _hold.SetEnabledAsync(true);
        await _pomodoro.StartAsync(25, Ct);
        Assert.Equal(FocusModeStatus.AlreadyOn, _pomodoro.Current.FocusStatus);
        Assert.True(await _hold.WantsSilenceAsync(Ct));

        await _hold.SetEnabledAsync(false); // the session still needs it
        Assert.Equal(Alarms, _focus.Profile);
        Assert.Equal(Off, _marker.Token);

        await _pomodoro.StopAsync();
        await Until(() => _focus.Profile == Off && _marker.Token is null);
    }

    [Fact]
    public async Task AHoldOutlivesTheSession()
    {
        await _hold.SetEnabledAsync(true);
        await _pomodoro.StartAsync(25, Ct);
        await _pomodoro.PauseAsync(Ct);
        Assert.False(await _hold.WantsSilenceAsync(Ct)); // a paused session lets notifications through
        await _pomodoro.StopAsync();

        Assert.False(await _hold.WantsSilenceAsync(Ct));
        Assert.Equal(Alarms, _focus.Profile);
        Assert.Equal(1, _focus.TurnOns);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task AHoldAskedForDuringASessionFollowsWhenItPausesOrEnds(bool pause)
    {
        await _pomodoro.StartAsync(25, Ct);
        await _hold.SetEnabledAsync(true);
        Assert.Null(_marker.Token); // the session owns it
        Assert.Equal(Off, _sessionMarker.Token);

        if (pause)
            await _pomodoro.PauseAsync(Ct);
        else
            await _pomodoro.StopAsync();

        await Until(() => _focus.Profile == Alarms && _marker.Token == Off);
        Assert.Null(_sessionMarker.Token);
        Assert.False(await _hold.WantsSilenceAsync(Ct));

        if (pause)
        {
            await _pomodoro.ResumeAsync(Ct);
            Assert.Equal(FocusModeStatus.AlreadyOn, _pomodoro.Current.FocusStatus);
        }
    }

    [Fact]
    public async Task ASessionEndingWithNothingWantedTouchesNothing()
    {
        await _pomodoro.StartAsync(25, Ct);
        await _pomodoro.StopAsync();
        await _hold.ShutdownAsync();

        Assert.Equal(1, _focus.TurnOns);
        Assert.Equal(1, _focus.Restores);
    }

    [Fact]
    public async Task ASessionThatBeginsWhileItIsTakenDoesNotLoseIt()
    {
        // The session reads "off" just before Lunar turns it on here, so both put "off" back later.
        _focus.BeforeTurnOn = () =>
        {
            _focus.BeforeTurnOn = null;
            return _pomodoro.StartAsync(25, Ct);
        };
        await _hold.SetEnabledAsync(true);
        Assert.Equal(FocusModeStatus.On, _pomodoro.Current.FocusStatus);

        await _pomodoro.StopAsync();

        await Until(() => _focus.Profile == Alarms && _marker.Token == Off); // not mistaken for a change by hand
        await _hold.ShutdownAsync();
        Assert.Equal(Off, _focus.Profile);
    }

    [Fact]
    public async Task ASessionThatBeginsWhileItIsLetGoKeepsIt()
    {
        await _hold.SetEnabledAsync(true);
        _focus.BeforeRestore = () =>
        {
            _focus.BeforeRestore = null;
            return _pomodoro.StartAsync(25, Ct);
        };

        await _hold.SetEnabledAsync(false);
        Assert.Equal(FocusModeStatus.AlreadyOn, _pomodoro.Current.FocusStatus);
        Assert.Equal(Alarms, _focus.Profile);

        await _pomodoro.StopAsync();
        await Until(() => _focus.Profile == Off && _marker.Token is null);
    }

    [Fact]
    public async Task ClosingDuringASessionPutsBackWhatWasThere()
    {
        await _hold.SetEnabledAsync(true);
        await _pomodoro.StartAsync(25, Ct);

        await _hold.SetEnabledAsync(false);
        await _pomodoro.ShutdownAsync();
        await _hold.ShutdownAsync();

        Assert.Equal(Off, _focus.Profile);
        Assert.Null(_marker.Token);
        Assert.Equal(1, _focus.TurnOns);
    }

    [Fact]
    public async Task AMarkerLeftByACrashIsRepairedOnce()
    {
        _focus.Profile = Alarms;
        _marker.Token = Off;

        Assert.True((await _hold.RecoverAsync(Ct)).IsSuccess);
        Assert.Equal(Off, _focus.Profile);
        Assert.Null(_marker.Token);

        Assert.True((await _hold.RecoverAsync(Ct)).IsSuccess);
        Assert.Equal(1, _focus.Restores);
    }

    [Theory]
    [InlineData(ErrorCode.InvalidInput, true)] // not a profile of Windows: no later start could use it either
    [InlineData(ErrorCode.Timeout, false)]
    public async Task ARepairThatFailsKeepsTheMarkerOnlyWhenItCanStillHelp(ErrorCode code, bool cleared)
    {
        _focus.Profile = Alarms;
        _marker.Token = Off;
        _focus.RestoreError = new OperationError(code, "No.");

        Assert.Equal(cleared, (await _hold.RecoverAsync(Ct)).IsSuccess);
        Assert.Equal(cleared, _marker.Token is null);
    }

    [Fact]
    public async Task AfterARefusalItIsNotTriedForEveryNotification()
    {
        _focus.TurnOnError = new OperationError(ErrorCode.Unsupported, "No.");

        await _hold.SetEnabledAsync(true);
        _focus.TurnOnError = null;
        Assert.False(await _hold.WantsSilenceAsync(Ct));

        Assert.Equal(Off, _focus.Profile);
        Assert.Null(_marker.Token);
        Assert.Equal("banners.hold.unavailable", Assert.Single(_log.Events).EventId);
    }

    [Fact]
    public async Task WithoutAMarkerNothingIsTurnedOn()
    {
        _marker.SaveError = new OperationError(ErrorCode.IoFailure, "No.");
        await _hold.SetEnabledAsync(true);
        Assert.Equal(Off, _focus.Profile);
        Assert.Equal(0, _focus.TurnOns);
    }

    [Fact]
    public async Task APutBackThatFailsKeepsTheMarkerAndIsTriedAgain()
    {
        await _hold.SetEnabledAsync(true);
        _focus.RestoreError = new OperationError(ErrorCode.Timeout, "No.");

        await _hold.SetEnabledAsync(false);
        Assert.Equal(Off, _marker.Token);

        _focus.RestoreError = null;
        await _hold.ShutdownAsync();
        Assert.Equal(Off, _focus.Profile);
        Assert.Null(_marker.Token);
    }

    [Fact]
    public async Task AWindowsThatCannotBeReadOrThrowsIsNeverTheCallersProblem()
    {
        _focus.ReadError = new OperationError(ErrorCode.Unsupported, "No.");
        await _hold.SetEnabledAsync(true);
        Assert.False(await _hold.WantsSilenceAsync(Ct));
        Assert.Equal(0, _focus.TurnOns);

        _focus.ReadError = null;
        _focus.ReadCrash = new InvalidOperationException("private");
        Assert.False(await _hold.WantsSilenceAsync(Ct));
        await _hold.SetEnabledAsync(false);
        await _hold.ShutdownAsync();
        Assert.All(_log.Events, e => Assert.DoesNotContain("private", e.ToString(), StringComparison.Ordinal));
    }

    [Fact]
    public async Task ACancelledQuestionIsNotSilence()
    {
        _focus.Profile = Priority;
        Assert.False(await _hold.WantsSilenceAsync(new CancellationToken(canceled: true)));
        Assert.True((await _hold.RecoverAsync(new CancellationToken(canceled: true))).IsCancelled);
    }

    private sealed class FakeLog : IDiagnosticLog
    {
        private readonly List<DiagnosticEvent> _events = [];

        public IReadOnlyList<DiagnosticEvent> Events
        {
            get
            {
                lock (_events)
                    return [.. _events.Where(e => e.Level >= DiagnosticLevel.Warning)];
            }
        }

        public void Write(DiagnosticEvent diagnosticEvent)
        {
            lock (_events)
                _events.Add(diagnosticEvent);
        }
    }

    private sealed class FakeRepository : ISettingsRepository
    {
        public Task<Result<SettingsLoadResult>> LoadAsync(CancellationToken cancellationToken) =>
            Task.FromResult(Result.Success(new SettingsLoadResult(LunarSettings.Defaults, SettingsRecovery.None)));

        public Task<Result> SaveAsync(LunarSettings settings, CancellationToken cancellationToken) => Task.FromResult(Result.Success());
    }

    private sealed class FakeFocus : IFocusModeControl
    {
        private volatile string _profile = Off;

        public string Profile
        {
            get => _profile;
            set => _profile = value;
        }

        public int TurnOns { get; private set; }

        public int Restores { get; private set; }

        public OperationError? ReadError { get; set; }

        public Exception? ReadCrash { get; set; }

        public OperationError? TurnOnError { get; set; }

        public OperationError? RestoreError { get; set; }

        public Func<Task>? BeforeTurnOn { get; set; }

        public Func<Task>? BeforeRestore { get; set; }

        public Task<Result<FocusModeState>> ReadAsync(CancellationToken ct)
        {
            if (ReadCrash is not null)
                throw ReadCrash;
            return Task.FromResult(ReadError is not null
                ? Result.Failure<FocusModeState>(ReadError)
                : Result.Success(new FocusModeState(Profile != Off, Profile)));
        }

        public async Task<Result> TurnOnAsync(CancellationToken ct)
        {
            if (BeforeTurnOn is { } before)
                await before();
            if (TurnOnError is not null)
                return Result.Failure(TurnOnError);
            TurnOns++;
            Profile = Alarms;
            return Result.Success();
        }

        public async Task<Result> RestoreAsync(string restoreToken, CancellationToken ct)
        {
            if (BeforeRestore is { } before)
                await before();
            if (RestoreError is not null)
                return Result.Failure(RestoreError);
            Restores++;
            Profile = restoreToken;
            return Result.Success();
        }
    }

    private sealed class FakeMarker : IFocusSessionMarker
    {
        private volatile string? _token;

        public string? Token
        {
            get => _token;
            set => _token = value;
        }

        public OperationError? SaveError { get; set; }

        public Task<Result<string?>> ReadAsync(CancellationToken ct) => Task.FromResult(Result.Success(Token));

        public Task<Result> SaveAsync(string restoreToken, CancellationToken ct)
        {
            if (SaveError is not null)
                return Task.FromResult(Result.Failure(SaveError));
            Token = restoreToken;
            return Task.FromResult(Result.Success());
        }

        public Task<Result> ClearAsync(CancellationToken ct)
        {
            Token = null;
            return Task.FromResult(Result.Success());
        }
    }

    // The session's own ticks never come.
    private sealed class StillTime : TimeProvider
    {
        public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period) => new Nothing();

        private sealed class Nothing : ITimer
        {
            public bool Change(TimeSpan dueTime, TimeSpan period) => true;

            public void Dispose()
            {
            }

            public ValueTask DisposeAsync() => ValueTask.CompletedTask;
        }
    }
}
