using System.Windows.Threading;
using Lunar.Application.Settings;
using Lunar.Application.Settings.Models;
using Lunar.Desktop.Shell;
using Lunar.Desktop.UITests.Features;
using Xunit;
using static Lunar.Desktop.UITests.Shell.IslandLookTests;

namespace Lunar.Desktop.UITests.Shell;

/// <summary>FE-79, ADR-0049: the switch of the island, over an island that only tells what was asked of it.</summary>
public sealed class IslandSwitchTests
{
    [Fact]
    public void AStartWithTheIslandOnHasItAtOnce() => RunOnSta(() =>
    {
        using var rig = new Rig(on: true);
        rig.Switch.Start();
        Assert.NotNull(rig.Switch.Current);
        Assert.Equal(["make 1"], rig.Happened);

        rig.Wait(rig.Switch.InitializeAsync());
        Assert.Equal(["make 1", "fill 1"], rig.Happened);
    });

    [Fact]
    public void AStartWithoutItOnlyRepairs() => RunOnSta(() =>
    {
        using var rig = new Rig(on: false);
        rig.Switch.Start();
        rig.Wait(rig.Switch.InitializeAsync());

        Assert.Null(rig.Switch.Current);
        Assert.Equal(["repair"], rig.Happened);
    });

    [Fact]
    public void TheSwitchWorksAtOnceInBothDirections() => RunOnSta(() =>
    {
        using var rig = new Rig(on: true);
        rig.Switch.Start();
        var told = new List<bool>();
        rig.Switch.Switched += () => told.Add(rig.Switch.Current is not null);

        rig.Turn(false);
        Assert.Null(rig.Switch.Current);
        rig.Turn(true);
        Assert.NotNull(rig.Switch.Current);

        // What must not be lost is saved before anything is closed, and the next one is a new one.
        Assert.Equal(["make 1", "let go 1", "close 1", "make 2", "fill 2"], rig.Happened);
        Assert.Equal([false, true], told);
        Assert.Equal(1, rig.Gone); // its memory can go back to Windows
    });

    [Fact]
    public void ThereIsNeverASecondIslandBeforeTheFirstHasGone() => RunOnSta(() =>
    {
        using var rig = new Rig(on: true) { Saving = new TaskCompletionSource() };
        rig.Switch.Start();
        rig.Turn(false, wait: false);
        rig.Turn(true, wait: false);
        rig.Turn(false, wait: false);
        rig.Turn(true, wait: false);
        Assert.Equal(["make 1", "let go 1"], rig.Happened);

        rig.Saving.SetResult();
        DockRig.Until(() => rig.Happened.Count == 5);
        rig.Wait(rig.Switch.Settled);
        Assert.Equal(["make 1", "let go 1", "close 1", "make 2", "fill 2"], rig.Happened); // what counts is the last wish
    });

    [Fact]
    public void AnIslandThatCannotBeMadeLeavesTheSwitchWorking() => RunOnSta(() =>
    {
        using var rig = new Rig(on: false) { Fails = true };
        rig.Switch.Start();
        rig.Turn(true);
        Assert.Null(rig.Switch.Current);

        rig.Fails = false;
        rig.Turn(false);
        rig.Turn(true);
        Assert.NotNull(rig.Switch.Current);
    });

    [Fact]
    public void ClosingLunarLetsGoOfTheIslandThatIsThere() => RunOnSta(() =>
    {
        using var rig = new Rig(on: true);
        rig.Switch.Start();

        // As when Lunar closes: waited for on this thread.
        Assert.True(rig.Switch.LetGoForExitAsync().Wait(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken));
        Assert.True(rig.Switch.CloseForExitAsync().Wait(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken));
        rig.Turn(false);
        Assert.Equal(["make 1", "let go 1", "close 1"], rig.Happened);
    });

    [Fact]
    public void ClosingLunarWhileTheIslandIsBeingSwitchedOffWaitsForIt() => RunOnSta(() =>
    {
        using var rig = new Rig(on: true) { Saving = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously) };
        rig.Switch.Start();
        rig.Turn(false, wait: false);
        var letGo = rig.Switch.LetGoForExitAsync();
        Assert.False(letGo.IsCompleted);

        rig.Saving.SetResult();
        Assert.True(letGo.Wait(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken));
        Assert.True(rig.Switch.CloseForExitAsync().Wait(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken));
        DockRig.Pump();
        rig.Wait(rig.Switch.Settled);
        Assert.Equal(["make 1", "let go 1", "close 1"], rig.Happened); // once, by whoever closes Lunar
    });

    private sealed class Rig : IDisposable
    {
        private int _made;

        public Rig(bool on)
        {
            var ui = Dispatcher.CurrentDispatcher;
            SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext(ui));
            var settings = LunarSettings.Defaults;
            Settings = new SettingsService(new SettingsWindowTests.Repository { Stored = settings with { Island = settings.Island with { Enabled = on } } });
            Settings.LoadAsync(CancellationToken.None).GetAwaiter().GetResult();
            Switch = new IslandSwitch<FakeIsland>(
                Settings,
                () =>
                {
                    if (Fails)
                        throw new InvalidOperationException();
                    Happened.Add($"make {++_made}");
                    return new FakeIsland(this, _made);
                },
                () =>
                {
                    Happened.Add("repair");
                    return Task.CompletedTask;
                },
                work => ui.BeginInvoke(work),
                gone: () => Gone++);
        }

        public int Gone { get; private set; }

        public List<string> Happened { get; } = [];

        public TaskCompletionSource? Saving { get; init; }

        public bool Fails { get; set; }

        public SettingsService Settings { get; }

        public IslandSwitch<FakeIsland> Switch { get; }

        public void Turn(bool on, bool wait = true)
        {
            Wait(Settings.UpdateAsync(s => s with { Island = s.Island with { Enabled = on } }, CancellationToken.None));
            DockRig.Pump();
            if (wait)
                Wait(Switch.Settled);
        }

        public void Wait(Task work)
        {
            DockRig.Until(() => work.IsCompleted);
            work.GetAwaiter().GetResult();
        }

        public void Dispose() => Settings.Dispose();
    }

    private sealed class FakeIsland(Rig rig, int number) : IIslandRun
    {
        public Task InitializeAsync() => Tell("fill");

        public async Task LetGoAsync()
        {
            await Tell("let go");
            if (rig.Saving is { } saving)
                await saving.Task.ConfigureAwait(false);
        }

        public ValueTask DisposeAsync() => new(Tell("close"));

        private Task Tell(string what)
        {
            rig.Happened.Add($"{what} {number}");
            return Task.CompletedTask;
        }
    }
}
