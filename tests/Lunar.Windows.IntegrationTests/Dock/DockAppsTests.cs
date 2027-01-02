using System.Diagnostics;
using Lunar.Application.Abstractions.Shell;
using Lunar.Application.Dock;
using Lunar.Application.Shell.Models;
using Lunar.Domain.Shared;
using Lunar.Windows.Dock;
using Lunar.Windows.Notifications;
using Lunar.Windows.Shell;
using Xunit;

namespace Lunar.Windows.IntegrationTests.Dock;

public sealed class DockAppsTests
{
    private static readonly string CharacterMap = Path.Combine(System.Environment.SystemDirectory, "charmap.exe");

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public void AButtonOfTheTaskbarThatIsNoAppIsLeftOut() // such as This PC
    {
        Assert.True(AppsFolder.Has("Microsoft.Windows.Explorer"));
        Assert.True(AppsFolder.Has(Path.Combine(global::System.Environment.SystemDirectory, "notepad.exe")));
        Assert.False(AppsFolder.Has("Microsoft.Windows.Computer"));
        Assert.False(AppsFolder.Has("Lunar.Tests.NoSuchApp!App"));
    }

    [Fact]
    public void WindowsWithoutATitleOrAnAppAreLeftOut()
    {
        var native = new FakeWindows();
        native.Add(1, "A", "one");
        native.Add(2, "A", "");
        native.Add(3, null, "frame of a Store app");
        native.Add(4, "B", "four", minimized: true);
        native.InFront = 1;
        using var windows = new WindowsAppWindows(native, TimeSpan.Zero);

        Assert.Equal([new AppWindow(1, "A", "one", false, true), new AppWindow(4, "B", "four", true, false)], windows.Read());
    }

    [Fact]
    public async Task ABurstIsOneEventAndABusyAppCannotPutItOff()
    {
        var native = new FakeWindows();
        using var windows = new WindowsAppWindows(native, TimeSpan.FromMilliseconds(100));
        var events = 0;
        windows.Changed += () => Interlocked.Increment(ref events);
        Assert.True(windows.Start().IsSuccess);

        var clock = Stopwatch.StartNew();
        while (clock.ElapsedMilliseconds < 450)
        {
            windows.OnWindowEvent(DockEvents.Destroy, 1, 0, 0);
            await Task.Delay(5, Ct);
        }

        Assert.InRange(Volatile.Read(ref events), 2, 5);
    }

    [Fact]
    public async Task ANewWindowIsLookedAtAgainAMomentLater()
    {
        using var windows = new WindowsAppWindows(new FakeWindows(), TimeSpan.FromMilliseconds(20));
        var events = 0;
        windows.Changed += () => Interlocked.Increment(ref events);
        Assert.True(windows.Start().IsSuccess);
        windows.OnWindowEvent(DockEvents.Show, 1, 0, 0);
        await Task.Delay(400, Ct);
        Assert.Equal(1, Volatile.Read(ref events));
        await Task.Delay(1200, Ct);
        Assert.Equal(2, Volatile.Read(ref events));
    }

    [Fact]
    public async Task PartsOfAWindowAndAStoppedListSayNothing()
    {
        var native = new FakeWindows();
        using var windows = new WindowsAppWindows(native, TimeSpan.FromMilliseconds(20));
        var events = 0;
        windows.Changed += () => Interlocked.Increment(ref events);
        Assert.True(windows.Start().IsSuccess);
        windows.OnWindowEvent(DockEvents.Show, 1, objectId: 1, 0);
        windows.OnWindowEvent(DockEvents.Show, 1, 0, childId: 2);
        windows.OnWindowEvent(DockEvents.Show, 0, 0, 0);
        native.TopLevel = false;
        windows.OnWindowEvent(DockEvents.Show, 1, 0, 0);
        native.TopLevel = true;
        windows.OnWindowEvent(DockEvents.Destroy, 1, 0, 0);
        windows.Stop();
        await Task.Delay(200, Ct);

        Assert.Equal(0, events);
        Assert.True(windows.ListenerThread!.Join(TimeSpan.FromSeconds(5)));
        Assert.Equal(native.Hooked, native.Unhooked);
    }

    [Fact]
    public void ARefusedHookIsAFailure()
    {
        using var windows = new WindowsAppWindows(new FakeWindows { RefusesHooks = true }, TimeSpan.Zero);
        Assert.Equal(ErrorCode.IoFailure, windows.Start().Error!.Code);
    }

    [Fact]
    public void AnAppWithMoreRightsGivesATypedRefusal()
    {
        var native = new FakeWindows { Obeys = false };
        native.Add(1, "Admin", "one");
        native.Add(2, "Admin", "two", minimized: true);
        using var windows = new WindowsAppWindows(native, TimeSpan.Zero);

        Assert.Equal(ErrorCode.AccessDenied, windows.BringForward(1).Error!.Code);
        Assert.Equal(ErrorCode.AccessDenied, windows.BringForward(2).Error!.Code);
        Assert.Equal(ErrorCode.AccessDenied, windows.Close(1).Error!.Code);
        native.InFront = 1;
        Assert.Equal(ErrorCode.AccessDenied, windows.Minimize(1).Error!.Code);
        Assert.Equal(ErrorCode.InvalidInput, windows.Minimize(9).Error!.Code);
    }

    [Fact]
    public void AMinimizedWindowIsShownFirst()
    {
        var native = new FakeWindows();
        native.Add(2, "A", "two", minimized: true);
        using var windows = new WindowsAppWindows(native, TimeSpan.Zero);
        Assert.True(windows.BringForward(2).IsSuccess);
        Assert.False(native.IsMinimized(2));
        Assert.Equal(2, native.InFront);
        Assert.True(windows.Minimize(2).IsSuccess);
        Assert.True(native.IsMinimized(2));
    }

    [Fact]
    public async Task EnterIsNeverPressedIntoAnotherApp()
    {
        var keys = new FakeKeys { TaskbarComes = false };
        Assert.Equal(ErrorCode.Unsupported, (await new WindowsShellPanels(keys).ToggleTrayIconsAsync(null, Ct)).Error!.Code);
        Assert.Equal(["5B+42"], keys.Pressed);
    }

    [Fact]
    public async Task TheTrayIconsOpenWithWindowsOwnKeys()
    {
        var keys = new FakeKeys { TaskbarComes = true };
        Assert.True((await new WindowsShellPanels(keys).ToggleTrayIconsAsync(null, Ct)).IsSuccess);
        Assert.Equal(["5B+42", "D"], keys.Pressed);
    }

    [Fact]
    public async Task TheSameButtonClosesTheTrayIcons()
    {
        var keys = new FakeKeys { Open = true, PanelHasTheKeyboard = true };
        Assert.True((await new WindowsShellPanels(keys).ToggleTrayIconsAsync(null, Ct)).IsSuccess);
        Assert.Equal(["1B"], keys.Pressed);
        Assert.False(keys.Open);

        var elsewhere = new FakeKeys { Open = true };
        Assert.Equal(ErrorCode.Unsupported, (await new WindowsShellPanels(elsewhere).ToggleTrayIconsAsync(null, Ct)).Error!.Code);
        Assert.Empty(elsewhere.Pressed); // never Escape into another app
    }

    // By itself it opens at the lower right, over the button (seen on Windows 11 26300).
    [Theory]
    [InlineData(1456, 1009, false, 1332, 758)]
    [InlineData(1456, 15, true, 1332, 58)]
    [InlineData(1800, 1009, false, 1601, 758)] // not past the edge of the tray
    public async Task ThePanelStandsNextToTheTrayAndNotOnTheArrow(int x, int y, bool below, int left, int top)
    {
        var keys = new FakeKeys { TaskbarComes = true };
        var place = new TrayIconsPlace(new PixelRect(x, y, 45, 50), new PixelRect(1450, below ? 10 : 1009, 444, below ? 40 : 50), below);
        Assert.True((await new WindowsShellPanels(keys).ToggleTrayIconsAsync(place, Ct)).IsSuccess);
        Assert.Equal(new PixelRect(left, top, 293, 243), keys.Area);
    }

    // Windows closes the panel when the mouse goes down on the button; the button must not open it again when the mouse goes up.
    [Fact]
    public async Task AClickThatClosedThePanelDoesNotOpenItAgain()
    {
        var keys = new FakeKeys { TaskbarComes = true };
        var panels = new WindowsShellPanels(keys);
        for (var i = 1; i <= 2; i++)
        {
            Assert.True((await panels.ToggleTrayIconsAsync(null, Ct)).IsSuccess);
            Assert.True(keys.Open);
            keys.Open = false; // the mouse went down
            await Task.Delay(i == 1 ? 1 : 150, Ct);
            Assert.True((await panels.ToggleTrayIconsAsync(null, Ct)).IsSuccess);
            Assert.False(keys.Open);
            Assert.Equal(2 * i, keys.Pressed.Count);
        }

        Assert.True((await panels.ToggleTrayIconsAsync(null, Ct)).IsSuccess);
        keys.Open = false; // closed by a click somewhere else, some time ago
        await Task.Delay(800, Ct);
        Assert.True((await panels.ToggleTrayIconsAsync(null, Ct)).IsSuccess);
        Assert.True(keys.Open);
        keys.Open = false;
    }

    // Opens and closes Windows' own panel: LUNAR_REAL_APPS=1.
    [Fact]
    public async Task TheRealPanelOpensAndCloses()
    {
        if (System.Environment.GetEnvironmentVariable("LUNAR_REAL_APPS") != "1")
            Assert.Skip("Opens a panel of Windows; set LUNAR_REAL_APPS=1.");
        var real = new User32ShellKeys();
        var panels = new WindowsShellPanels(real);
        for (var i = 0; i < 3; i++)
        {
            var clock = Stopwatch.StartNew();
            Assert.True((await panels.ToggleTrayIconsAsync(null, Ct)).IsSuccess);
            Assert.True(real.IsShown("TopLevelWindowForOverflowXamlIsland"));
            TestContext.Current.SendDiagnosticMessage($"open after {clock.ElapsedMilliseconds} ms, in front: {DockNative.ClassOf(DockNative.GetForegroundWindow())}");
            await Task.Delay(500, Ct);
            clock.Restart();
            Assert.True((await panels.ToggleTrayIconsAsync(null, Ct)).IsSuccess);
            Assert.False(real.IsShown("TopLevelWindowForOverflowXamlIsland"));
            TestContext.Current.SendDiagnosticMessage($"closed after {clock.ElapsedMilliseconds} ms, in front: {DockNative.ClassOf(DockNative.GetForegroundWindow())}");
            await Task.Delay(500, Ct);
        }
    }

    [Fact]
    public void AWindowWithAnIdThatIsNoAppCountsAsItsProgram()
    {
        var map = Path.Combine(global::System.Environment.SystemDirectory, "charmap.exe");
        var folder = new AppsFolder();
        var program = folder.KeyOf(map);
        Assert.Equal("Microsoft.Windows.Explorer", User32AppWindows.Key("Microsoft.Windows.Explorer", () => map, folder));
        Assert.Equal(program, User32AppWindows.Key("Lunar.Tests.Profile1", () => map, folder));
        Assert.Equal(program, User32AppWindows.Key(null, () => map, folder));
        Assert.True(AppsFolder.Has(program));
        Assert.Null(User32AppWindows.Key(null, () => null, folder));
        Assert.Equal("Lunar.Tests.Profile1", User32AppWindows.Key("Lunar.Tests.Profile1", () => null, folder)); // nothing better is known
        Assert.Null(User32AppWindows.Key(null, () => @"C:\Windows\System32\ApplicationFrameHost.exe", folder));
    }

    [Theory]
    [InlineData(@"\\server\share\app.exe")]
    [InlineData(@"C:\Windows\notepad.exe.txt")]
    [InlineData(@"C:\Windows\win.ini")]
    [InlineData(@"C:\no such folder\app.exe")]
    [InlineData(@"C:app.exe")]
    public void OnlyAProgramOnThisPcCanBeOpenedByItsPath(string path)
    {
        Assert.False(WindowsAppCatalog.IsProgram(path));
        Assert.Equal(ErrorCode.InvalidInput, new WindowsAppCatalog(new WindowsAppLauncher()).Open(path).Error!.Code);
    }

    [Fact]
    public void StraightAlphaBecomesPremultipliedAndNoAlphaBecomesSolid()
    {
        byte[] straight = [200, 100, 0, 128, 0, 0, 0, 0];
        AppsFolder.Premultiply(straight);
        Assert.Equal([100, 50, 0, 128, 0, 0, 0, 0], straight);

        byte[] ready = [100, 50, 0, 128];
        AppsFolder.Premultiply(ready);
        Assert.Equal([100, 50, 0, 128], ready);

        byte[] none = [10, 20, 30, 0];
        AppsFolder.Premultiply(none);
        Assert.Equal([10, 20, 30, 255], none);
    }

    // Reads the real Applications folder; File Explorer is on every Windows.
    [Fact]
    public async Task FileExplorerHasANameAndAPictureAndIsReadOnce()
    {
        var catalog = new WindowsAppCatalog(new WindowsAppLauncher());
        var face = await catalog.DescribeAsync("Microsoft.Windows.Explorer", Ct);
        if (face is null)
            Assert.Skip("This Windows has no Start menu entries.");
        Assert.NotEmpty(face.Name);
        Assert.NotNull(face.Icon);
        Assert.Equal(face.Icon.Width * face.Icon.Height * 4, face.Icon.Pixels.Length);
        Assert.Contains(face.Icon.Pixels, value => value != 0);
        Assert.Same(face, await catalog.DescribeAsync("microsoft.windows.explorer", Ct));
        Assert.Null(await catalog.DescribeAsync("No.Such.App", Ct));
    }

    // Opens, moves and closes a window of Character Map: LUNAR_REAL_APPS=1.
    [Fact]
    public async Task ARealAppOpensComesForwardMinimizesAndCloses()
    {
        if (System.Environment.GetEnvironmentVariable("LUNAR_REAL_APPS") != "1")
            Assert.Skip("Opens a real app; set LUNAR_REAL_APPS=1.");
        var catalog = new WindowsAppCatalog(new WindowsAppLauncher());
        using var windows = new WindowsAppWindows();
        var changes = 0;
        windows.Changed += () => Interlocked.Increment(ref changes);
        Assert.True(windows.Start().IsSuccess);
        var before = windows.Read().Select(window => window.Id).ToHashSet();
        Assert.True(catalog.Open(CharacterMap).IsSuccess);

        AppWindow? mine = null;
        await Until(() => (mine = windows.Read().FirstOrDefault(window => !before.Contains(window.Id))) is not null);
        TestContext.Current.SendDiagnosticMessage("opened as " + mine!.App);
        try
        {
            Assert.NotNull(await catalog.DescribeAsync(mine.App, Ct));
            Assert.True(windows.Minimize(mine.Id).IsSuccess);
            Assert.True(windows.Read().Single(window => window.Id == mine.Id).IsMinimized);
            var forward = windows.BringForward(mine.Id);
            TestContext.Current.SendDiagnosticMessage("forward: " + (forward.Error?.Code.ToString() ?? "yes"));
        }
        finally
        {
            Assert.True(windows.Close(mine.Id).IsSuccess);
        }

        await Until(() => windows.Read().All(window => window.Id != mine.Id));
        Assert.True(Volatile.Read(ref changes) >= 2);
        var clock = Stopwatch.StartNew();
        for (var i = 0; i < 20; i++)
            windows.Read();
        TestContext.Current.SendDiagnosticMessage($"one look {clock.Elapsed.TotalMilliseconds / 20:0.00} ms");
        TestContext.Current.SendDiagnosticMessage("on the taskbar: " + catalog.OnTaskbar().Count);
        Assert.NotEmpty(catalog.OnTaskbar());
    }

    private static async Task Until(Func<bool> done)
    {
        for (var i = 0; !done() && i < 200; i++)
            await Task.Delay(50, Ct);
        Assert.True(done());
    }

    private sealed class FakeKeys : IShellKeys
    {
        public bool TaskbarComes { get; init; }
        public List<string> Pressed { get; } = [];

        public bool Press(IReadOnlyList<ushort> keys)
        {
            Pressed.Add(string.Join('+', keys.Select(key => key.ToString("X", System.Globalization.CultureInfo.InvariantCulture))));
            Open = Pressed[^1] switch { "1B" => false, "D" => true, _ => Open };
            return true;
        }

        public bool IsTaskbarInFront() => TaskbarComes;

        public bool Open { get; set; }

        public bool PanelHasTheKeyboard { get; init; }

        public bool IsInFront(string windowClass) => PanelHasTheKeyboard;

        public bool IsShown(string windowClass) => Open;

        public PixelRect Area { get; private set; } = new(1370, 835, 293, 243);

        public PixelRect? AreaOf(string windowClass) => Area;

        public void MoveTo(string windowClass, int x, int y) => Area = new PixelRect(x, y, Area.Width, Area.Height);
    }

    private sealed class FakeWindows : IAppWindowNative
    {
        private readonly Dictionary<nint, (string? App, string Title, bool Minimized)> _windows = [];

        public nint InFront { get; set; }
        public bool TopLevel { get; set; } = true;
        public bool Obeys { get; init; } = true;
        public bool RefusesHooks { get; init; }
        public int Hooked { get; private set; }
        public int Unhooked { get; private set; }

        public void Add(nint window, string? app, string title, bool minimized = false) => _windows[window] = (app, title, minimized);

        public IReadOnlyList<nint> Windows() => [.. _windows.Keys];

        public nint Front() => InFront;

        public bool Exists(nint window) => _windows.ContainsKey(window);

        public bool IsTopLevel(nint window, bool gone) => TopLevel;

        public bool IsMinimized(nint window) => _windows[window].Minimized;

        public string Title(nint window) => _windows[window].Title;

        public uint ProcessOf(nint window) => 7;

        public string? App(nint window, uint process) => _windows[window].App;

        public void ToFront(nint window)
        {
            if (Obeys)
                InFront = window;
        }

        public bool Restore(nint window) => Set(window, false);

        public bool Minimize(nint window) => Set(window, true);

        public bool AskToClose(nint window) => Obeys;

        public nint Hook(uint first, uint last, WinEventCallback callback)
        {
            if (RefusesHooks)
                return 0;
            return ++Hooked;
        }

        public void Unhook(nint hook) => Unhooked++;

        private bool Set(nint window, bool minimized)
        {
            if (Obeys)
                _windows[window] = _windows[window] with { Minimized = minimized };
            return Obeys;
        }
    }
}
