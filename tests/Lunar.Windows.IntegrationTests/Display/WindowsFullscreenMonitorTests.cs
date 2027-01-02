using System.Collections.Concurrent;
using System.Diagnostics;
using Lunar.Application.Abstractions.Diagnostics;
using Lunar.Application.Shell.Models;
using Lunar.Domain.Shared;
using Lunar.Windows.Display;
using Lunar.Windows.Environment;
using Lunar.Windows.Shell;
using Xunit;

namespace Lunar.Windows.IntegrationTests.Display;

/// <summary>
/// The full-screen monitor (ADR-0031, BE-54): the rule on recorded windows, the events, and the real thing with a window of another
/// process. The real test takes the foreground for a few seconds, so it runs only when LUNAR_REAL_POINTER is set.
/// </summary>
public sealed class WindowsFullscreenMonitorTests(ITestOutputHelper output)
{
    private const string DisplayId = "\\\\.\\DISPLAY1";
    private static readonly PixelRect Display = new(0, 0, 1920, 1080);
    private static readonly PixelRect Work = new(0, 0, 1920, 1020);
    private static readonly PixelRect Second = new(1920, 0, 2560, 1440);

    private readonly RecordingLog _log = new();

    // ---- the rule; sizes and styles as recorded on a 1920x1080 display at 125 % --------------------------------

    private static FrontWindow Window(PixelRect bounds, bool caption = false, bool maximized = false, bool shown = true, bool shell = false, bool lunar = false, bool aside = false) =>
        new(bounds, caption, maximized, shown, shell, lunar, aside);

    [Fact]
    public void AnAppThatCoversTheWholeDisplayIsFullScreen()
    {
        Assert.True(FullscreenRule.Fills(Window(Display), Display, Work)); // borderless: a game, a slide show, a browser after F11
        Assert.True(FullscreenRule.Fills(Window(Display), Display, Display)); // the same with a taskbar that hides itself
        Assert.True(FullscreenRule.Fills(Window(Display, maximized: true), Display, Display)); // full screen from maximized, no caption
        Assert.True(FullscreenRule.Fills(Window(Display, caption: true), Display, Work)); // a Store app keeps the caption style
    }

    [Fact]
    public void AMaximizedWindowIsNotFullScreenWithAnyTaskbar()
    {
        Assert.False(FullscreenRule.Fills(Window(new PixelRect(-9, -9, 1938, 1038), caption: true, maximized: true), Display, Work));
        Assert.False(FullscreenRule.Fills(Window(new PixelRect(-9, -9, 1938, 1098), caption: true, maximized: true), Display, Display)); // the taskbar hides itself
        Assert.False(FullscreenRule.Fills(Window(Work), Display, Work));
        Assert.False(FullscreenRule.Fills(Window(new PixelRect(100, 100, 800, 600), caption: true), Display, Work));
    }

    [Fact]
    public void TheDesktopTheTaskbarALunarWindowAndAHiddenWindowNeverCount()
    {
        Assert.False(FullscreenRule.Fills(Window(Display, shell: true), Display, Work));
        Assert.False(FullscreenRule.Fills(Window(Display, lunar: true), Display, Work)); // the translation overlay
        Assert.False(FullscreenRule.Fills(Window(Display, shown: false), Display, Work));
        Assert.False(FullscreenRule.Fills(Window(Display), new PixelRect(0, 0, 0, 0), Work));
    }

    [Theory]
    [InlineData("Progman", true)]
    [InlineData("WorkerW", true)]
    [InlineData("Shell_TrayWnd", true)]
    [InlineData("Shell_SecondaryTrayWnd", true)]
    [InlineData("Windows.UI.Core.CoreWindow", true)] // Start and Search are as large as the display
    [InlineData("XamlExplorerHostIslandWindow", true)] // Task View and Alt+Tab
    [InlineData("CabinetWClass", false)] // File Explorer can really go full screen
    [InlineData("ApplicationFrameWindow", false)] // Store apps
    [InlineData("Chrome_WidgetWin_1", false)]
    [InlineData("screenClass", false)] // a PowerPoint slide show
    public void TheWindowsShellIsKnownByItsWindowClasses(string name, bool shell) => Assert.Equal(shell, FullscreenRule.IsShellClass(name));

    [Fact]
    public void EachDisplayIsJudgedOnItsOwn()
    {
        var film = Window(Second);
        Assert.True(FullscreenRule.Fills(film, Second, Second));
        Assert.False(FullscreenRule.Fills(film, Display, Work));

        var acrossBoth = Window(new PixelRect(0, 0, 4480, 1440));
        Assert.True(FullscreenRule.Fills(acrossBoth, Display, Work));
        Assert.True(FullscreenRule.Fills(acrossBoth, Second, Second));

        // Maximized on a second display without a taskbar covers it, and is still an ordinary window.
        Assert.False(FullscreenRule.Fills(Window(new PixelRect(1912, -8, 2576, 1456), caption: true, maximized: true), Second, Second));
    }

    // ADR-0051: the dock steps away for these.
    [Fact]
    public void AMaximizedOrSnappedWindowTakesTheLowerEdgeOfItsDisplay()
    {
        Assert.True(FullscreenRule.TakesLowerEdge(Window(Work, caption: true, maximized: true), Display, Work));
        Assert.True(FullscreenRule.TakesLowerEdge(Window(Display, caption: true, maximized: true), Display, Display)); // no taskbar
        Assert.True(FullscreenRule.TakesLowerEdge(Window(new PixelRect(960, 0, 960, 1080), caption: true), Display, Display)); // the right half
        Assert.True(FullscreenRule.TakesLowerEdge(Window(new PixelRect(0, 541, 960, 540), caption: true), Display, Display)); // the lower left quarter

        Assert.False(FullscreenRule.TakesLowerEdge(Window(new PixelRect(0, 0, 960, 540), caption: true), Display, Display)); // the upper left quarter
        Assert.False(FullscreenRule.TakesLowerEdge(Window(new PixelRect(300, 200, 800, 600), caption: true), Display, Display));
        Assert.False(FullscreenRule.TakesLowerEdge(Window(new PixelRect(300, 600, 800, 600), caption: true), Display, Display)); // pushed half off the display
        Assert.False(FullscreenRule.TakesLowerEdge(Window(Second, caption: true, maximized: true), Display, Display)); // on the other display
    }

    [Fact]
    public void TheDesktopOverlaysLunarAndHiddenWindowsDoNotTakeTheLowerEdge()
    {
        Assert.False(FullscreenRule.TakesLowerEdge(Window(Display, shell: true), Display, Display));
        Assert.False(FullscreenRule.TakesLowerEdge(Window(Display, caption: true, maximized: true, lunar: true), Display, Display));
        Assert.False(FullscreenRule.TakesLowerEdge(Window(Display, caption: true, maximized: true, shown: false), Display, Display));
        Assert.False(FullscreenRule.TakesLowerEdge(Window(Display, caption: true, maximized: true, aside: true), Display, Display));
        Assert.False(FullscreenRule.TakesLowerEdge(Window(Display), Display, Display)); // an overlay without a frame; a game counts as full screen
    }

    [Fact]
    public void TheLowerEdgeIsAskedOfEveryWindowAndAnUnknownDisplayIsATypedFailure()
    {
        var native = new FakeNative { Front = Window(new PixelRect(300, 200, 800, 600), caption: true) };
        using var monitor = new WindowsFullscreenMonitor(native, TimeSpan.FromMilliseconds(20), _log);
        Assert.False(monitor.IsLowerEdgeTaken(DisplayId).Value);
        native.Behind = Window(Work, caption: true, maximized: true);
        Assert.True(monitor.IsLowerEdgeTaken(DisplayId).Value);
        Assert.Equal(ErrorCode.DeviceUnavailable, monitor.IsLowerEdgeTaken("\\\\.\\DISPLAY9").Error!.Code);
    }

    // ---- answers and failures ---------------------------------------------------------------------------------

    [Fact]
    public void AnUnreadableWindowOrDisplayIsATypedFailureAndNoWindowIsNoFullScreen()
    {
        var native = new FakeNative { Front = Window(Display) };
        using var monitor = new WindowsFullscreenMonitor(native, TimeSpan.FromMilliseconds(20), _log);
        Assert.True(monitor.IsFullscreen(DisplayId).Value);
        Assert.Equal(ErrorCode.DeviceUnavailable, monitor.IsFullscreen("\\\\.\\DISPLAY9").Error!.Code);

        native.Readable = false;
        Assert.Equal(ErrorCode.DeviceUnavailable, monitor.IsFullscreen(DisplayId).Error!.Code);

        native.Readable = true;
        native.Front = null;
        Assert.False(monitor.IsFullscreen(DisplayId).Value);

        Assert.Equal(2, _log.Events.Count);
        Assert.All(_log.Events, e =>
        {
            Assert.Equal(("display.fullscreen.failed", (ErrorCode?)ErrorCode.DeviceUnavailable), (e.EventId, e.Error));
            Assert.DoesNotContain("DISPLAY9", e.ToString()); // fixed names and codes only
        });
    }

    // ---- events -----------------------------------------------------------------------------------------------

    [Fact]
    public async Task ABurstBecomesOneChange()
    {
        using var monitor = new WindowsFullscreenMonitor(new FakeNative(), TimeSpan.FromMilliseconds(120), _log);
        var changes = 0;
        monitor.Changed += () => Interlocked.Increment(ref changes);

        for (var i = 0; i < 200; i++)
            monitor.OnWindowEvent(i % 2 == 0 ? FullscreenEvents.LocationChange : FullscreenEvents.Foreground, FakeNative.FrontHandle, 0, 0);
        await Task.Delay(500, TestContext.Current.CancellationToken);

        Assert.Equal(1, changes);
    }

    [Fact]
    public async Task ThePointerPartsOfWindowsAndWindowsBehindAreIgnored()
    {
        using var monitor = new WindowsFullscreenMonitor(new FakeNative(), TimeSpan.FromMilliseconds(20), _log);
        var changes = 0;
        monitor.Changed += () => Interlocked.Increment(ref changes);

        monitor.OnWindowEvent(FullscreenEvents.LocationChange, 0, -9, 0); // the mouse pointer
        monitor.OnWindowEvent(FullscreenEvents.LocationChange, FakeNative.FrontHandle, -8, 0); // a caret
        monitor.OnWindowEvent(FullscreenEvents.LocationChange, FakeNative.FrontHandle, 0, 3);
        monitor.OnWindowEvent(FullscreenEvents.LocationChange, 99, 0, 0); // a window behind
        await Task.Delay(250, TestContext.Current.CancellationToken);

        Assert.Equal(0, changes);
    }

    [Fact]
    public async Task AThrowingHandlerIsIsolatedAndLoggedWithoutItsMessage()
    {
        using var monitor = new WindowsFullscreenMonitor(new FakeNative(), TimeSpan.FromMilliseconds(10), _log);
        monitor.Changed += () => throw new InvalidOperationException("Secret App");
        monitor.OnWindowEvent(FullscreenEvents.Foreground, FakeNative.FrontHandle, 0, 0);
        for (var i = 0; i < 100 && _log.Events.IsEmpty; i++)
            await Task.Delay(20, TestContext.Current.CancellationToken);

        var text = Assert.Single(_log.Events).ToString();
        Assert.Contains("display.fullscreen.handler.failed", text);
        Assert.DoesNotContain("Secret", text);
    }

    // ---- lifetime --------------------------------------------------------------------------------------------

    [Fact]
    public void DisposingReleasesEveryHookAndEndsTheThread()
    {
        var native = new FakeNative { FrontThreadId = 7 };
        var monitor = new WindowsFullscreenMonitor(native, TimeSpan.FromMilliseconds(20), _log);
        Assert.True(monitor.Start().IsSuccess);
        var thread = monitor.ListenerThread!;
        Assert.True(monitor.Start().IsSuccess); // harmless
        Assert.Same(thread, monitor.ListenerThread);
        Assert.Equal(4, native.Hooks.Count);
        Assert.Contains(7u, native.Threads); // place and size: only the thread of the window in front
        Assert.True(thread.IsBackground);

        monitor.Dispose();
        monitor.Dispose();

        Assert.True(thread.Join(TimeSpan.FromSeconds(5)));
        Assert.Empty(native.Hooks);
        Assert.Equal(ErrorCode.InvalidInput, monitor.Start().Error!.Code);
        monitor.OnWindowEvent(FullscreenEvents.Foreground, FakeNative.FrontHandle, 0, 0); // a late event is harmless
        Assert.Empty(_log.Events);
    }

    [Fact]
    public void HooksWindowsRefusesAreATypedFailureThatCanBeTriedAgain()
    {
        var native = new FakeNative { Refuse = true };
        using var monitor = new WindowsFullscreenMonitor(native, TimeSpan.FromMilliseconds(20), _log);
        Assert.Equal(ErrorCode.IoFailure, monitor.Start().Error!.Code);
        Assert.True(monitor.ListenerThread!.Join(TimeSpan.FromSeconds(5)));
        Assert.Empty(native.Hooks);
        Assert.Equal("display.fullscreen.listener.failed", Assert.Single(_log.Events).EventId);

        native.Refuse = false;
        Assert.True(monitor.Start().IsSuccess);
    }

    [Fact]
    public void TheRealHooksStartAndStopAndTheRealWindowInFrontCanBeRead()
    {
        for (var i = 0; i < 20; i++)
        {
            var monitor = new WindowsFullscreenMonitor(_log);
            Assert.True(monitor.Start().IsSuccess);
            monitor.Dispose();
            Assert.True(monitor.ListenerThread!.Join(TimeSpan.FromSeconds(5)));
        }

        using var displays = new MonitorInfoProvider();
        var layout = displays.GetDisplays();
        if (layout.IsFailure)
            Assert.Skip("No display in this session.");
        using var real = new WindowsFullscreenMonitor(_log);
        foreach (var display in layout.Value)
        {
            Assert.True(real.IsLowerEdgeTaken(display.Id).IsSuccess);
            Assert.True(real.IsFullscreen(display.Id) is { IsSuccess: true } or { Error.Code: ErrorCode.DeviceUnavailable });
        }
    }

    [Fact]
    public void ARealWindowOfAnotherAppIsReportedWhileItIsFullScreenAndNotAfterwards()
    {
        if (string.IsNullOrEmpty(System.Environment.GetEnvironmentVariable("LUNAR_REAL_POINTER")))
            Assert.Skip("Covers the screen for a few seconds. Set LUNAR_REAL_POINTER=1 to run it.");

        using var displays = new MonitorInfoProvider();
        var id = displays.GetDisplays().Value[0].Id;
        using var monitor = new WindowsFullscreenMonitor(_log);
        var changes = new ConcurrentQueue<long>();
        var clock = Stopwatch.StartNew();
        monitor.Changed += () => changes.Enqueue(clock.ElapsedMilliseconds);
        Assert.True(monitor.Start().IsSuccess);

        // Normal, maximized, full screen like F11, back, then closed. It names each step on its output.
        const string script = "Add-Type -AssemblyName System.Windows.Forms; $f = New-Object Windows.Forms.Form; $f.TopMost = $true; $f.SetBounds(200, 200, 500, 300); "
            + "$s = 0; $t = New-Object Windows.Forms.Timer; $t.Interval = 1200; $t.add_Tick({ $script:s++; switch ($script:s) { "
            + "1 { $f.Activate(); [Console]::WriteLine('normal') } "
            + "2 { $f.WindowState = 'Maximized'; [Console]::WriteLine('maximized') } "
            + "3 { $f.WindowState = 'Normal'; $f.FormBorderStyle = 'None'; $f.Bounds = [Windows.Forms.Screen]::PrimaryScreen.Bounds; [Console]::WriteLine('full') } "
            + "4 { $f.FormBorderStyle = 'Sizable'; $f.SetBounds(200, 200, 500, 300); [Console]::WriteLine('back') } "
            + "5 { $f.FormBorderStyle = 'None'; $f.Bounds = [Windows.Forms.Screen]::PrimaryScreen.Bounds; [Console]::WriteLine('full again') } "
            + "6 { [Console]::WriteLine('closed'); $f.Close() } } }); $t.Start(); [void]$f.ShowDialog()";
        using var app = Process.Start(new ProcessStartInfo("powershell.exe")
        {
            ArgumentList = { "-NoProfile", "-STA", "-Command", "Add-Type -Name D -Namespace N -MemberDefinition '[DllImport(\"user32.dll\")] public static extern bool SetProcessDPIAware();'; [void][N.D]::SetProcessDPIAware(); " + script },
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true
        })!;
        try
        {
            var seen = new Dictionary<string, bool>();
            var taken = new Dictionary<string, bool>();
            while (app.StandardOutput.ReadLine() is { } step)
            {
                Thread.Sleep(600);
                seen[step] = monitor.IsFullscreen(id).Value;
                taken[step] = monitor.IsLowerEdgeTaken(id).Value;
                output.WriteLine($"{step}: full screen = {seen[step]}, lower edge taken = {taken[step]}, changes = {changes.Count}");
            }

            var expected = new Dictionary<string, bool>
            {
                ["normal"] = false,
                ["maximized"] = false,
                ["full"] = true,
                ["back"] = false,
                ["full again"] = true,
                ["closed"] = false
            };
            Assert.Equal(expected, seen);
            Assert.True(taken["maximized"]); // the other steps depend on what else is open
            Assert.True(changes.Count >= 4, $"Only {changes.Count} changes were reported.");
            Assert.Empty(_log.Events);
        }
        finally
        {
            if (!app.HasExited)
                app.Kill();
            app.WaitForExit();
        }
    }

    [Fact]
    public void FollowingAWindowThatIsBeingDraggedCostsLittle()
    {
        if (string.IsNullOrEmpty(System.Environment.GetEnvironmentVariable("LUNAR_REAL_POINTER")))
            Assert.Skip("Moves a window over the screen for a few seconds. Set LUNAR_REAL_POINTER=1 to run it.");

        using var monitor = new WindowsFullscreenMonitor(_log);
        var changes = 0;
        monitor.Changed += () => Interlocked.Increment(ref changes);
        Assert.True(monitor.Start().IsSuccess);

        // Moves its own window in front about as often as a fast mouse reports, for five seconds, and prints how often.
        const string script = "Add-Type -AssemblyName System.Windows.Forms; $f = New-Object Windows.Forms.Form; $f.TopMost = $true; $f.SetBounds(200, 200, 300, 200); $f.Show(); $f.Activate(); "
            + "[Windows.Forms.Application]::DoEvents(); [Console]::WriteLine('go'); $n = 0; $w = [Diagnostics.Stopwatch]::StartNew(); while ($w.ElapsedMilliseconds -lt 5000) { "
            + "$f.Left = 200 + ($n % 400); $n++; [Windows.Forms.Application]::DoEvents(); if ($n % 2) { [Threading.Thread]::Sleep(1) } }; [Console]::WriteLine($n); $f.Close()";
        using var app = Process.Start(new ProcessStartInfo("powershell.exe")
        {
            ArgumentList = { "-NoProfile", "-STA", "-Command", script },
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true
        })!;
        Assert.Equal("go", app.StandardOutput.ReadLine());
        using var self = Process.GetCurrentProcess();
        var before = self.TotalProcessorTime;
        var clock = Stopwatch.StartNew();
        var moves = app.StandardOutput.ReadLine();
        self.Refresh();
        var share = (self.TotalProcessorTime - before) / clock.Elapsed;
        app.WaitForExit();

        output.WriteLine($"{moves} moves in {clock.Elapsed.TotalSeconds:0.0} s: {share:P1} of one core, {changes} changes");
        Assert.True(share < 0.05, $"{share:P1} of one core");
        Assert.InRange(changes, 0, 5); // still one burst, plus the window appearing
    }

    private sealed class FakeNative : IFullscreenNative
    {
        public const nint FrontHandle = 42;
        private int _next = 1;

        public FrontWindow? Front { get; set; }

        public bool Readable { get; set; } = true;

        public bool Refuse { get; set; }

        public uint FrontThreadId { get; set; }

        public ConcurrentDictionary<nint, uint> Hooks { get; } = new();

        public ICollection<uint> Threads => Hooks.Values;

        public bool TryGetDisplay(string displayId, out PixelRect bounds, out PixelRect workArea)
        {
            (bounds, workArea) = (Display, Work);
            return displayId == DisplayId;
        }

        public bool TryGetFrontWindow(out FrontWindow? window)
        {
            window = Readable ? Front : null;
            return Readable;
        }

        public FrontWindow? Behind { get; set; }

        public bool AnyWindow(Func<FrontWindow, bool> isLike) => (Front is { } front && isLike(front)) || (Behind is { } behind && isLike(behind));

        public bool IsFront(nint hwnd) => hwnd == FrontHandle;

        public uint FrontThread() => FrontThreadId;

        public nint Hook(uint firstEvent, uint lastEvent, uint thread, WinEventCallback callback)
        {
            if (Refuse)
                return 0;
            var hook = Interlocked.Increment(ref _next);
            Hooks[hook] = thread;
            return hook;
        }

        public void Unhook(nint hook) => Hooks.TryRemove(hook, out _);
    }

    private sealed class RecordingLog : IDiagnosticLog
    {
        public ConcurrentQueue<DiagnosticEvent> Events { get; } = new();

        public void Write(DiagnosticEvent diagnosticEvent) => Events.Enqueue(diagnosticEvent);
    }
}
