using System.Diagnostics;
using Lunar.Application.Shell.Models;
using Lunar.Domain.Shared;
using Lunar.Windows.Shell;
using Xunit;

namespace Lunar.Windows.IntegrationTests.Shell;

public sealed class WindowsTaskbarControlTests
{
    private static readonly PixelRect Main = new(0, 0, 1920, 1080);
    private static readonly PixelRect Second = new(1920, 0, 1280, 720);

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task ItSlidesAwayFirstAndIsHiddenAfterThat()
    {
        var native = new FakeNative(2) { SecondIsOnMain = true };
        using var control = new WindowsTaskbarControl(native);

        Assert.True((await control.StepAsideAsync(Main, Ct)).IsSuccess);
        Assert.Equal(["hides True", "hide 1", "hide 2"], native.Calls);
        Assert.True(control.HidesItself().Value);

        Assert.True(control.PutBack(false).IsSuccess);
        Assert.False(control.HidesItself().Value);
        Assert.All(native.Bars(), bar => Assert.True(native.IsShown(bar)));
    }

    [Fact]
    public async Task OnEveryOtherDisplayItOnlyHidesItself() // FE-77
    {
        var native = new FakeNative(2);
        using var control = new WindowsTaskbarControl(native);

        Assert.True((await control.StepAsideAsync(Main, Ct)).IsSuccess);
        Assert.Equal((false, true, true), (native.IsShown(1), native.IsShown(2), native.HidesItself()));

        Assert.True((await control.StepAsideAsync(Second, Ct)).IsSuccess); // the dock went there
        Assert.Equal((true, false), (native.IsShown(1), native.IsShown(2)));

        Assert.True((await control.StepAsideAsync(new PixelRect(3200, 0, 800, 600), Ct)).IsSuccess); // a display without a taskbar
        Assert.Equal((true, true), (native.IsShown(1), native.IsShown(2)));
    }

    [Fact]
    public async Task ExplorerShowingItOnceMoreIsNotTheEnd()
    {
        var native = new FakeNative(1) { ShowsAgain = 1 };
        using var control = new WindowsTaskbarControl(native);
        Assert.True((await control.StepAsideAsync(Main, Ct)).IsSuccess);
        Assert.False(native.IsShown(1));
    }

    [Fact]
    public async Task ATaskbarThatKeepsComingBackIsAFailure()
    {
        var native = new FakeNative(1) { ShowsAgain = int.MaxValue };
        using var control = new WindowsTaskbarControl(native);
        Assert.Equal(ErrorCode.Unsupported, (await control.StepAsideAsync(Main, Ct)).Error!.Code);
    }

    [Fact]
    public void ItIsBackOnlyWhenItStays()
    {
        var native = new FakeNative(1) { HidesOnceMoreAfterTheChange = true };
        using var control = new WindowsTaskbarControl(native);
        Assert.True(control.PutBack(false).IsSuccess);
        Assert.True(native.IsShown(1));
    }

    [Fact]
    public async Task WithoutATaskbarItSaysSo()
    {
        using var control = new WindowsTaskbarControl(new FakeNative(0));
        Assert.Equal(ErrorCode.DeviceUnavailable, control.HidesItself().Error!.Code);
        Assert.Equal(ErrorCode.DeviceUnavailable, (await control.StepAsideAsync(Main, Ct)).Error!.Code);
        Assert.Equal(ErrorCode.DeviceUnavailable, control.PutBack(false).Error!.Code);
    }

    [Fact]
    public void OnlyTheGuardsOwnArgumentsStartAGuard()
    {
        Assert.Equal(12, TaskbarGuardProcess.From(["--taskbar-guard", "12"]));
        Assert.Null(TaskbarGuardProcess.From([]));
        Assert.Null(TaskbarGuardProcess.From(["--taskbar-guard"]));
        Assert.Null(TaskbarGuardProcess.From(["--taskbar-guard", "-3"]));
        Assert.Null(TaskbarGuardProcess.From(["--uninstall-cleanup", "3"]));
    }

    [Fact]
    public void AGuardThatCannotStartIsAFailure()
    {
        using var guard = new TaskbarGuardProcess(Path.Combine(Path.GetTempPath(), "no-such-lunar.exe"));
        Assert.Equal(ErrorCode.IoFailure, guard.Start().Error!.Code);
        guard.Stop();
    }

    // Moves the real taskbar for about two seconds: LUNAR_REAL_TASKBAR=1.
    [Fact]
    public async Task TheRealTaskbarStepsAsideAndComesBackAsItWas()
    {
        if (System.Environment.GetEnvironmentVariable("LUNAR_REAL_TASKBAR") != "1")
            Assert.Skip("Moves the real taskbar; set LUNAR_REAL_TASKBAR=1.");
        using var control = new WindowsTaskbarControl();
        var native = new User32Taskbar();
        var before = control.HidesItself();
        Assert.True(before.IsSuccess);
        var renewed = new TaskCompletionSource();
        control.Renewed += () => renewed.TrySetResult();
        var clock = Stopwatch.StartNew();
        try
        {
            Assert.True((await control.StepAsideAsync(native.DisplayOf(native.Bars()[0]), Ct)).IsSuccess);
            TestContext.Current.SendDiagnosticMessage($"away after {clock.ElapsedMilliseconds} ms");
            Assert.All(native.Bars(), bar => Assert.False(native.IsShown(bar)));
            Assert.True(control.Watch().IsSuccess);
            // Shown by somebody else: it is noticed.
            renewed = new TaskCompletionSource();
            native.Show(native.Bars()[0], true);
            await renewed.Task.WaitAsync(TimeSpan.FromSeconds(3), Ct);
            native.Show(native.Bars()[0], false);
            renewed = new TaskCompletionSource();
            // What Explorer sends when it has made a new taskbar, here to Lunar only.
            PostMessage(control.ListenerWindow, TaskbarNative.RegisterWindowMessage("TaskbarCreated"), 0, 0);
        }
        finally
        {
            Assert.True(control.PutBack(before.Value).IsSuccess);
        }

        await renewed.Task.WaitAsync(TimeSpan.FromSeconds(5), Ct);
        await Task.Delay(700, Ct);
        Assert.Equal(before.Value, control.HidesItself().Value);
        Assert.All(native.Bars(), bar => Assert.True(native.IsShown(bar)));
    }

    [System.Runtime.InteropServices.DllImport("user32.dll", EntryPoint = "PostMessageW")]
    [return: System.Runtime.InteropServices.MarshalAs(System.Runtime.InteropServices.UnmanagedType.Bool)]
    private static extern bool PostMessage(nint window, uint message, nint wParam, nint lParam);

    private sealed class FakeNative(int count) : ITaskbarNative
    {
        private readonly HashSet<nint> _hidden = [];
        private bool _hides;
        private int _polls;
        private int _looks;

        public List<string> Calls { get; } = [];
        public int ShowsAgain { get; set; }
        public bool HidesOnceMoreAfterTheChange { get; set; }
        public bool SecondIsOnMain { get; set; }

        public PixelRect DisplayOf(nint bar) => bar == 1 || SecondIsOnMain ? Main : Second;

        public IReadOnlyList<nint> Bars() => [.. Enumerable.Range(1, count).Select(i => (nint)i)];

        public bool HidesItself() => _hides;

        public void SetHidesItself(bool value)
        {
            _hides = value;
            Calls.Add("hides " + value);
        }

        public bool IsShown(nint bar)
        {
            if (_hidden.Contains(bar) && ShowsAgain > 0)
            {
                ShowsAgain--;
                _hidden.Remove(bar);
            }

            if (HidesOnceMoreAfterTheChange && ++_looks == 3)
                _hidden.Add(bar);
            return !_hidden.Contains(bar);
        }

        public void Show(nint bar, bool shown)
        {
            if (shown)
            {
                _hidden.Remove(bar);
                return;
            }

            Calls.Add("hide " + bar);
            _hidden.Add(bar);
        }

        public int VisibleThickness(nint bar) => _hides && ++_polls > 3 ? 2 : 60;
    }
}
