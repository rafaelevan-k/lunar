using Lunar.Application.Abstractions.Diagnostics;
using Lunar.Application.Abstractions.Settings;
using Lunar.Application.Abstractions.Shell;
using Lunar.Application.Settings;
using Lunar.Application.Settings.Models;
using Lunar.Application.Shell.Models;
using Lunar.Desktop.Shell;
using Lunar.Domain.Shared;
using Xunit;

namespace Lunar.Desktop.UITests.Shell;

// FE-42, ADR-0029: every transition of the duplicate hider over the real SettingsService, with the display port, the display events and the
// island replaced. Whether a real projector in Duplicate mode is reported is the owner's manual check (see the FE-42 evidence).
public sealed class DuplicateDisplayHiderTests : IDisposable
{
    internal sealed class Repository : ISettingsRepository
    {
        public LunarSettings Stored { get; set; } = LunarSettings.Defaults;

        public Task<Result<SettingsLoadResult>> LoadAsync(CancellationToken cancellationToken) =>
            Task.FromResult(Result.Success(new SettingsLoadResult(Stored, SettingsRecovery.None)));

        public Task<Result> SaveAsync(LunarSettings settings, CancellationToken cancellationToken)
        {
            Stored = settings;
            return Task.FromResult(Result.Success());
        }
    }

    private sealed class Duplication : IDisplayDuplication
    {
        public Result<bool> Answer { get; set; } = Result.Success(false);

        public int Calls { get; private set; }

        public Result<bool> IsDuplicating()
        {
            Calls++;
            return Answer;
        }
    }

    private sealed class Environment : IWindowEnvironment
    {
        public event Action? DisplaysChanged;

        public int Listeners => DisplaysChanged?.GetInvocationList().Length ?? 0;

        public void Raise() => DisplaysChanged?.Invoke();

        public Result Start() => Result.Success();

        public Result<IReadOnlyList<DisplayInfo>> GetDisplays() => Result.Success<IReadOnlyList<DisplayInfo>>([]);

        public void Dispose()
        {
        }
    }

    private sealed class Island : IIslandVisibility
    {
        public bool IsOpen { get; set; }

        public bool Visible { get; private set; } = true;

        public List<string> Calls { get; } = [];

        public void Collapse()
        {
            Calls.Add("collapse");
            IsOpen = false;
        }

        public void Hide()
        {
            Calls.Add("hide");
            Visible = false;
        }

        public void Show()
        {
            Calls.Add("show");
            Visible = true;
        }
    }

    private sealed class Log : IDiagnosticLog
    {
        public List<string> Events { get; } = [];

        public void Write(DiagnosticEvent diagnosticEvent) => Events.Add(diagnosticEvent.EventId);
    }

    private readonly Repository _repository = new();
    private readonly Duplication _duplication = new();
    private readonly Environment _environment = new();
    private readonly Island _island = new();
    private readonly Log _log = new();
    private readonly List<Action> _posted = [];
    private readonly SettingsService _settings;
    private DuplicateDisplayHider? _hider;
    private int _changes;

    public DuplicateDisplayHiderTests() => _settings = new SettingsService(_repository);

    public void Dispose()
    {
        _hider?.Dispose();
        _settings.Dispose();
    }

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static Result<bool> Unreadable => Result.Failure<bool>(new OperationError(ErrorCode.DeviceUnavailable, "no layout"));

    // The display event arrives on a thread-pool thread and is posted to the UI thread; RunPosted plays that UI thread.
    private async Task<DuplicateDisplayHider> Start(bool duplicating = false, bool settingOn = true)
    {
        _repository.Stored = LunarSettings.Defaults with { Privacy = new PrivacySettings { HideWhenDuplicated = settingOn } };
        await _settings.LoadAsync(Ct);
        _duplication.Answer = Result.Success(duplicating);
        _hider = new DuplicateDisplayHider(_duplication, _environment, _settings, _island, _posted.Add, _log);
        _hider.Changed += () => _changes++;
        _hider.Start();
        return _hider;
    }

    private void RunPosted()
    {
        var work = _posted.ToList();
        _posted.Clear();
        work.ForEach(w => w());
    }

    private void DisplaysChange(Result<bool> answer)
    {
        _duplication.Answer = answer;
        _environment.Raise();
        RunPosted();
    }

    private async Task SetSetting(bool on)
    {
        Assert.True((await _settings.UpdateAsync(s => s with { Privacy = s.Privacy with { HideWhenDuplicated = on } }, Ct)).IsSuccess);
        RunPosted();
    }

    [Fact]
    public async Task NotDuplicatedAtStartTheIslandIsShownAndNothingIsTouched()
    {
        var hider = await Start(duplicating: false);

        Assert.False(hider.IsHidden);
        Assert.Empty(_island.Calls);
        Assert.Empty(_log.Events);
    }

    [Fact]
    public async Task DuplicatedAtStartTheCallerIsToldNotToShowTheIsland()
    {
        var hider = await Start(duplicating: true);

        Assert.True(hider.IsHidden);
        Assert.Empty(_island.Calls); // the island was never shown, so there is nothing to hide
        Assert.Equal(["display.duplicate.on"], _log.Events);
    }

    [Fact]
    public async Task WhenDuplicationStartsAnOpenIslandIsCollapsedThenHidden()
    {
        var hider = await Start();
        _island.IsOpen = true;

        DisplaysChange(Result.Success(true));

        Assert.True(hider.IsHidden);
        Assert.Equal(["collapse", "hide"], _island.Calls);
        Assert.False(_island.Visible);
        Assert.Equal(1, _changes);
        Assert.Equal(["display.duplicate.on"], _log.Events);
    }

    [Fact]
    public async Task AClosedIslandIsHiddenWithoutCollapsing()
    {
        await Start();

        DisplaysChange(Result.Success(true));

        Assert.Equal(["hide"], _island.Calls);
    }

    [Fact]
    public async Task WhenDuplicationEndsTheIslandComesBackClosed()
    {
        var hider = await Start();
        _island.IsOpen = true;
        DisplaysChange(Result.Success(true));

        DisplaysChange(Result.Success(false));

        Assert.False(hider.IsHidden);
        Assert.Equal(["collapse", "hide", "show"], _island.Calls);
        Assert.True(_island.Visible);
        Assert.False(_island.IsOpen);
        Assert.Equal(2, _changes);
        Assert.Equal(["display.duplicate.on", "display.duplicate.off"], _log.Events);
    }

    [Fact]
    public async Task ABurstOfDisplayChangesHidesAndShowsOnlyOnce()
    {
        await Start();

        for (var i = 0; i < 10; i++)
            DisplaysChange(Result.Success(true));
        for (var i = 0; i < 10; i++)
            DisplaysChange(Result.Success(false));

        Assert.Equal(["hide", "show"], _island.Calls);
        Assert.Equal(2, _changes);
    }

    [Fact]
    public async Task TenFastDuplicateAndExtendChangesLeaveOneVisibleIsland()
    {
        var hider = await Start();

        for (var i = 0; i < 10; i++)
        {
            DisplaysChange(Result.Success(true));
            DisplaysChange(Result.Success(false));
        }

        Assert.False(hider.IsHidden);
        Assert.True(_island.Visible);
        Assert.Equal(10, _island.Calls.Count(c => c == "hide"));
        Assert.Equal(10, _island.Calls.Count(c => c == "show"));
    }

    [Fact]
    public async Task WithTheSettingOffTheIslandStaysWhileDuplicated()
    {
        var hider = await Start(duplicating: true, settingOn: false);

        DisplaysChange(Result.Success(true));

        Assert.False(hider.IsHidden);
        Assert.Empty(_island.Calls);
        Assert.Equal(0, _duplication.Calls); // with the setting off Windows is not even asked
    }

    [Fact]
    public async Task TurningTheSettingOffWhileHiddenShowsTheIslandAtOnce()
    {
        var hider = await Start();
        DisplaysChange(Result.Success(true));

        await SetSetting(false);

        Assert.False(hider.IsHidden);
        Assert.Equal(["hide", "show"], _island.Calls);
    }

    [Fact]
    public async Task TurningTheSettingOnWhileDuplicatedHidesTheIslandAtOnce()
    {
        var hider = await Start(duplicating: true, settingOn: false);

        await SetSetting(true);

        Assert.True(hider.IsHidden);
        Assert.Equal(["hide"], _island.Calls);
    }

    [Fact]
    public async Task AnUnrelatedSettingsChangeDoesNotAskWindowsAgain()
    {
        await Start();
        var before = _duplication.Calls;

        Assert.True((await _settings.UpdateAsync(s => s with { Appearance = s.Appearance with { ReduceMotion = true } }, Ct)).IsSuccess);
        RunPosted();

        Assert.Equal(before, _duplication.Calls);
    }

    [Fact]
    public async Task AnUnreadableLayoutAtStartNeverHides()
    {
        _duplication.Answer = Unreadable;
        _repository.Stored = LunarSettings.Defaults;
        await _settings.LoadAsync(Ct);
        _hider = new DuplicateDisplayHider(_duplication, _environment, _settings, _island, _posted.Add, _log);
        _hider.Start();

        Assert.False(_hider.IsHidden);
        Assert.Empty(_island.Calls);
    }

    [Fact]
    public async Task AnUnreadableLayoutWhileHiddenBringsTheIslandBack()
    {
        var hider = await Start();
        DisplaysChange(Result.Success(true));

        DisplaysChange(Unreadable);

        Assert.False(hider.IsHidden);
        Assert.Equal(["hide", "show"], _island.Calls);
    }

    [Fact]
    public async Task NothingRunsBeforeTheUiThreadTakesThePostedWork()
    {
        var hider = await Start();
        _duplication.Answer = Result.Success(true);

        _environment.Raise(); // a thread-pool thread: the island must not be touched here

        Assert.False(hider.IsHidden);
        Assert.Empty(_island.Calls);
        RunPosted();
        Assert.True(hider.IsHidden);
    }

    [Fact]
    public async Task DisposingStopsFollowingDisplaysAndSettings()
    {
        var hider = await Start();
        Assert.Equal(1, _environment.Listeners);

        hider.Dispose();
        DisplaysChange(Result.Success(true));
        await SetSetting(false);

        Assert.Equal(0, _environment.Listeners);
        Assert.Empty(_island.Calls);
    }
}
