using System.Windows.Interop;
using System.Windows.Threading;
using Lunar.Application.Abstractions.Diagnostics;
using Lunar.Application.Abstractions.Shell;
using Lunar.Application.Settings;
using Lunar.Application.Settings.Models;
using Lunar.Application.Shell.Models;
using Lunar.Application.Shell.UseCases;
using Lunar.Desktop.Shell;
using Lunar.Desktop.UITests.Features;
using Lunar.Domain.Shared;
using Xunit;

namespace Lunar.Desktop.UITests.Shell;

/// <summary>
/// FE-44, ADR-0031: one owner of the reasons to hide, and the full-screen reason, over the real SettingsService and the real duplicate hider.
/// Real films, games and slide shows are the owner's check.
/// </summary>
public sealed class FullscreenHiderTests : IDisposable
{
    private const string Here = "\\\\.\\DISPLAY1";
    private const string Elsewhere = "\\\\.\\DISPLAY2";

    private sealed class Monitor : IFullscreenMonitor
    {
        public event Action? Changed;

        /// <summary>The display an app fills, or null.</summary>
        public string? Filled { get; set; }

        public bool Unreadable { get; set; }

        public bool Refuse { get; set; }

        public int Starts { get; private set; }

        public int Calls { get; private set; }

        public int Listeners => Changed?.GetInvocationList().Length ?? 0;

        public Result Start()
        {
            Starts++;
            return Refuse ? Result.Failure(new OperationError(ErrorCode.IoFailure, "No.")) : Result.Success();
        }

        public Result<bool> IsFullscreen(string displayId)
        {
            Calls++;
            return Unreadable ? Result.Failure<bool>(new OperationError(ErrorCode.DeviceUnavailable, "No.")) : Result.Success(displayId == Filled);
        }

        public Result<bool> IsLowerEdgeTaken(string displayId) => Result.Success(false);

        public void Raise() => Changed?.Invoke();

        public void Dispose()
        {
        }
    }

    private sealed class Duplication : IDisplayDuplication
    {
        public bool On { get; set; }

        public Result<bool> IsDuplicating() => Result.Success(On);
    }

    private sealed class Displays : IWindowEnvironment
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

        public bool Visible { get; private set; }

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
        public List<DiagnosticEvent> Events { get; } = [];

        public void Write(DiagnosticEvent diagnosticEvent) => Events.Add(diagnosticEvent);
    }

    private readonly DuplicateDisplayHiderTests.Repository _repository = new();
    private readonly SettingsService _settings;
    private readonly Monitor _monitor = new();
    private readonly Duplication _duplication = new();
    private readonly Displays _displays = new();
    private readonly Island _island = new();
    private readonly ManualTimer _timer = new();
    private readonly Log _log = new();
    private readonly List<Action> _posted = [];
    private readonly IslandVisibility _visibility;
    private string? _display = Here;
    private DuplicateDisplayHider? _duplicates;
    private FullscreenHider? _fullscreen;

    public FullscreenHiderTests()
    {
        _settings = new SettingsService(_repository);
        _visibility = new IslandVisibility(_island);
    }

    public void Dispose()
    {
        _fullscreen?.Dispose();
        _duplicates?.Dispose();
        _settings.Dispose();
    }

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    // As App does: both reasons are known before the island is first shown.
    private async Task Start(bool settingOn = true)
    {
        _repository.Stored = LunarSettings.Defaults with { Island = LunarSettings.Defaults.Island with { HideInFullscreen = settingOn } };
        await _settings.LoadAsync(Ct);
        _duplicates = new DuplicateDisplayHider(_duplication, _displays, _settings, _visibility.For(HideReason.Duplicated), _posted.Add);
        _duplicates.Start();
        _visibility.Set(HideReason.Duplicated, _duplicates.IsHidden);
        _fullscreen = new FullscreenHider(_monitor, _displays, _settings, () => _display, _visibility, _timer, _posted.Add, _log);
        _fullscreen.Start();
        _visibility.Start();
    }

    private void RunPosted()
    {
        var work = _posted.ToList();
        _posted.Clear();
        work.ForEach(w => w());
    }

    private void Fullscreen(string? display)
    {
        _monitor.Filled = display;
        _monitor.Raise();
        RunPosted();
    }

    private void Duplicate(bool on)
    {
        _duplication.On = on;
        _displays.Raise();
        RunPosted();
    }

    private async Task Change(Func<IslandSettings, IslandSettings> change)
    {
        Assert.True((await _settings.UpdateAsync(s => s with { Island = change(s.Island) }, Ct)).IsSuccess);
        RunPosted();
    }

    // ---- hiding and coming back --------------------------------------------------------------------------------

    [Fact]
    public async Task AFilmHidesTheIslandAndItComesBackClosedAfterwards()
    {
        await Start();
        Assert.True(_island.Visible);
        _island.IsOpen = true;

        Fullscreen(Here);
        Assert.Equal(["show", "collapse", "hide"], _island.Calls);
        Assert.True(_visibility.IsHidden);

        Fullscreen(null);
        Assert.True(_island.Visible);
        Assert.False(_island.IsOpen);
        Assert.Equal(["display.fullscreen.on", "display.fullscreen.off"], _log.Events.Select(e => e.EventId));
        Assert.All(_log.Events, e => Assert.DoesNotContain("DISPLAY", e.ToString()));
    }

    [Fact]
    public async Task AFilmThatAlreadyRunsAtStartIsNeverCovered()
    {
        _monitor.Filled = Here;
        await Start();

        Assert.Empty(_island.Calls);
        Fullscreen(null);
        Assert.Equal(["show"], _island.Calls);
    }

    [Fact]
    public async Task FullScreenOnAnotherDisplayLeavesTheIslandAlone()
    {
        await Start();
        Fullscreen(Elsewhere);
        Assert.Equal(["show"], _island.Calls);

        // The user moves the island there: it is asked again once the island has moved.
        await Change(i => i with { PreferredMonitorId = Elsewhere });
        _display = Elsewhere;
        Assert.True(_island.Visible);
        _timer.Fire();
        Assert.False(_island.Visible);
    }

    [Fact]
    public async Task WhatCannotBeReadNeverHides()
    {
        await Start();
        Fullscreen(Here);
        _monitor.Unreadable = true;
        Fullscreen(Here);
        Assert.True(_island.Visible);

        _monitor.Unreadable = false;
        _display = null; // no display could be read
        Fullscreen(Here);
        Assert.True(_island.Visible);
    }

    [Fact]
    public async Task AMonitorThatCannotStartLeavesTheIslandVisibleAndUsable()
    {
        _monitor.Refuse = true;
        await Start();
        Assert.True(_island.Visible);
        Assert.True(_visibility.OpenForUser());
    }

    // ---- the reasons together ---------------------------------------------------------------------------------

    public static TheoryData<string> Orders()
    {
        // D/d: duplication starts and ends; F/f: full screen starts and ends. Every order in which each ends after it started.
        var data = new TheoryData<string>();
        foreach (var order in new[] { "DdFf", "DFdf", "DFfd", "FfDd", "FDfd", "FDdf" })
            data.Add(order);
        return data;
    }

    [Theory]
    [MemberData(nameof(Orders))]
    public async Task TheIslandShowsOnlyWhenNoReasonIsLeft(string order)
    {
        await Start();
        var (duplicated, full) = (false, false);
        foreach (var step in order)
        {
            if (char.ToUpperInvariant(step) == 'D')
                Duplicate(duplicated = step == 'D');
            else
                Fullscreen((full = step == 'F') ? Here : null);

            Assert.Equal(!duplicated && !full, _island.Visible);
            Assert.Equal(duplicated || full, _visibility.HasReason); // Lunar's own pop-ups wait for this
            Assert.Equal(duplicated, _visibility.Has(HideReason.Duplicated));
            Assert.Equal(full, _visibility.Has(HideReason.Fullscreen));
        }
    }

    // ---- opened on purpose ------------------------------------------------------------------------------------

    [Fact]
    public async Task OpenedOverAFilmItStaysUntilItClosesAndThenHidesAgain()
    {
        await Start();
        Fullscreen(Here);

        Assert.True(_visibility.OpenForUser());
        _island.IsOpen = true;
        Assert.True(_island.Visible);
        Assert.True(_visibility.HasReason); // pop-ups still wait

        Fullscreen(null); // Lunar is in front now, so Windows reports no full-screen app
        Assert.True(_visibility.Has(HideReason.Fullscreen));
        Assert.True(_island.Visible);

        _island.IsOpen = false;
        _monitor.Filled = Here;
        _visibility.Closed();
        Assert.False(_island.Visible);
        Assert.Equal(FullscreenHider.SettleTime, _timer.Delay);
        _timer.Fire();
        Assert.False(_island.Visible); // the film is in front again
    }

    [Fact]
    public async Task WhenTheFilmEndedMeanwhileTheIslandComesBackAfterClosing()
    {
        await Start();
        Fullscreen(Here);
        _visibility.OpenForUser();
        _monitor.Filled = null;

        _visibility.Closed();
        _timer.Fire();

        Assert.True(_island.Visible);
        Assert.False(_visibility.HasReason);
    }

    [Fact]
    public async Task WhileDuplicatedItCannotBeOpenedEvenOverAFilm()
    {
        await Start();
        Fullscreen(Here);
        _visibility.OpenForUser();
        _island.IsOpen = true;

        Duplicate(true);
        Assert.False(_island.Visible);
        Assert.False(_visibility.OpenForUser());
        Assert.False(_island.Visible);

        Duplicate(false);
        Assert.False(_island.Visible); // the film is still there
        Assert.True(_visibility.OpenForUser());
    }

    [Fact]
    public async Task OpeningAndClosingWithoutAReasonChangesNothing()
    {
        await Start();
        Assert.True(_visibility.OpenForUser());
        _visibility.Closed();
        Assert.Equal(["show"], _island.Calls);
        Assert.Null(_timer.Pending);
    }

    // ---- the switch -------------------------------------------------------------------------------------------

    [Fact]
    public async Task TheSwitchAppliesAtOnceAndOffNothingIsFollowed()
    {
        _monitor.Filled = Here;
        await Start(settingOn: false);
        Assert.True(_island.Visible);
        Assert.Equal((0, 0), (_monitor.Starts, _monitor.Calls));

        await Change(i => i with { HideInFullscreen = true });
        Assert.False(_island.Visible);
        Assert.Equal(1, _monitor.Starts);

        _visibility.OpenForUser();
        await Change(i => i with { HideInFullscreen = false }); // also while opened over the film
        Assert.True(_island.Visible);
        Assert.False(_visibility.HasReason);
    }

    [Fact]
    public async Task NothingRunsOffTheUiThreadAndDisposingStopsEverything()
    {
        await Start();
        _monitor.Filled = Here;
        _monitor.Raise();
        Assert.True(_island.Visible); // only posted
        RunPosted();
        Assert.False(_island.Visible);

        _fullscreen!.Dispose();
        _duplicates!.Dispose();
        Assert.Equal((0, 0), (_monitor.Listeners, _displays.Listeners));
        Fullscreen(null);
        Assert.False(_island.Visible);
    }

    // ---- the real window --------------------------------------------------------------------------------------

    [Fact]
    public void TheRealWindowHidesAgainWhenThePanelHasClosed() => RunOnSta(() =>
    {
        var viewModel = new IslandViewModel(new TransitionIsland(new PomodoroPageTests.MovableClock()));
        var window = new IslandWindow { DataContext = viewModel, Width = 380, Height = 320 };
        _ = new WindowInteropHelper(window).EnsureHandle();
        var visibility = new IslandVisibility(new IslandWindowVisibility(window, viewModel));
        visibility.Follow(viewModel);
        visibility.Set(HideReason.Fullscreen, true);
        visibility.Start();
        Assert.False(window.IsVisible);

        Assert.True(visibility.OpenForUser());
        Assert.True(window.IsVisible);
        viewModel.Toggle();
        viewModel.CompleteExpansion();
        viewModel.Collapse();
        Assert.True(window.IsVisible); // the closing movement is still seen
        viewModel.CompleteCollapse();
        Assert.False(window.IsVisible);
        window.Close();
    });

    private static void RunOnSta(Action action)
    {
        Exception? failure = null;
        var thread = new Thread(() =>
        {
            try
            {
                SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext(Dispatcher.CurrentDispatcher));
                action();
            }
            catch (Exception ex)
            {
                failure = ex;
            }
            finally
            {
                StaDispatcher.ShutDownCurrent();
            }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();
        if (failure is not null)
            System.Runtime.ExceptionServices.ExceptionDispatchInfo.Throw(failure);
    }
}
