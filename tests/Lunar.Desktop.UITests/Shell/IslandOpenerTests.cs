using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Windows.Controls;
using System.Windows.Threading;
using Lunar.Application.Abstractions.Shell;
using Lunar.Application.Shell;
using Lunar.Desktop.Features.Eyes;
using Lunar.Desktop.Navigation;
using Lunar.Desktop.Shell;
using Lunar.Desktop.UITests.Features;
using Lunar.Windows.Shell;
using Xunit;

namespace Lunar.Desktop.UITests.Shell;

/// <summary>
/// FE-45, ADR-0032: the shortcut, the tray and a second launch open the island and give the keyboard back. The window, the keyboard and the
/// other app are fakes; the last test presses real keys, so it runs only when LUNAR_REAL_POINTER is set.
/// </summary>
public sealed class IslandOpenerTests
{
    private sealed class Screen : IIslandVisibility
    {
        public IslandViewModel? Island { get; set; }

        public bool Visible { get; private set; }

        public bool IsOpen => Island!.IsExpandedLayout;

        public void Collapse() => Island!.Collapse();

        public void Hide() => Visible = false;

        public void Show() => Visible = true;
    }

    private sealed class Keyboard : IIslandKeyboard
    {
        public bool HasKeyboard { get; set; }

        public int Entered { get; private set; }

        public void Take() => HasKeyboard = true;

        public void EnterPages() => Entered++;
    }

    private sealed class OtherApp(Keyboard keyboard) : IForegroundReturn
    {
        public bool IsRemembered { get; private set; }

        public int Returns { get; private set; }

        public void Remember()
        {
            Assert.False(keyboard.HasKeyboard); // Lunar must never remember itself
            IsRemembered = true;
        }

        public void Forget() => IsRemembered = false;

        public bool Return()
        {
            Assert.True(keyboard.HasKeyboard); // never taken from another app
            var had = IsRemembered;
            IsRemembered = false;
            keyboard.HasKeyboard = false;
            Returns++;
            return had;
        }
    }

    private readonly Screen _screen = new();
    private readonly Keyboard _keyboard = new();
    private readonly OtherApp _app;
    private readonly IslandViewModel _island = new();
    private readonly IslandVisibility _visibility;
    private readonly IslandOpener _opener;

    public IslandOpenerTests()
    {
        _app = new OtherApp(_keyboard);
        _screen.Island = _island;
        _visibility = new IslandVisibility(_screen);
        _visibility.Follow(_island);
        _visibility.Start();
        _opener = new IslandOpener(_island, _visibility, _keyboard, _app);
    }

    [Fact]
    public void TheShortcutOpensWithTheKeyboardInsideAndPressedAgainClosesAndGivesItBack()
    {
        _opener.Toggle();
        Assert.Equal(IslandVisualState.Expanding, _island.State);
        Assert.True(_keyboard.HasKeyboard);
        _island.CompleteExpansion();
        Assert.Equal(1, _keyboard.Entered);

        _opener.Toggle();
        Assert.Equal(IslandVisualState.Collapsing, _island.State);
        Assert.False(_keyboard.HasKeyboard); // at once, not after the animation
        Assert.Equal(1, _app.Returns);
        _island.CompleteCollapse();
        Assert.Equal(1, _app.Returns);
    }

    [Fact]
    public void EscapeGivesTheKeyboardBackToo()
    {
        _opener.Open();
        _island.CompleteExpansion();
        _island.CollapseCommand.Execute(null);
        Assert.Equal(1, _app.Returns);
    }

    [Fact]
    public void PressedDuringTheAnimationsItTurnsAround()
    {
        _opener.Toggle();
        _opener.Toggle();
        Assert.Equal(IslandVisualState.Collapsing, _island.State);
        Assert.Equal(1, _app.Returns);

        _opener.Toggle();
        Assert.Equal(IslandVisualState.Expanding, _island.State);
        Assert.True(_keyboard.HasKeyboard);
        Assert.True(_app.IsRemembered);
    }

    [Fact]
    public void AnIslandOpenedWithTheMouseClosesAndTheOtherAppIsLeftAlone()
    {
        _island.Toggle();
        _island.CompleteExpansion();
        Assert.False(_app.IsRemembered);

        _opener.Toggle();

        Assert.Equal(IslandVisualState.Collapsing, _island.State);
        Assert.Equal(0, _app.Returns);
    }

    [Fact]
    public void AfterAClickInAnotherAppTheKeyboardStaysThere()
    {
        _opener.Toggle();
        _island.CompleteExpansion();
        _keyboard.HasKeyboard = false; // Windows gave it to the app that was clicked
        _island.Collapse();
        Assert.Equal(0, _app.Returns);
        Assert.False(_app.IsRemembered);
    }

    [Fact]
    public void OpenInTheTrayBringsTheKeyboardToAnIslandThatIsOpenAlready()
    {
        _island.Toggle();
        _island.CompleteExpansion();
        _opener.Open();
        Assert.Equal(IslandVisualState.Expanded, _island.State);
        Assert.True(_keyboard.HasKeyboard);
        Assert.Equal(1, _keyboard.Entered);

        _opener.Open(); // twice: the app from before is still the one to go back to
        Assert.True(_app.IsRemembered);
        _island.Collapse();
        Assert.Equal(1, _app.Returns);
    }

    [Fact]
    public void WhileTheScreenIsDuplicatedNothingHappens()
    {
        _visibility.Set(HideReason.Duplicated, true);
        _opener.Toggle();
        _opener.Open();
        Assert.Equal(IslandVisualState.Idle, _island.State);
        Assert.False(_screen.Visible);
        Assert.False(_keyboard.HasKeyboard);
        Assert.False(_app.IsRemembered);
    }

    [Fact]
    public void OverAFullScreenAppItOpensAndHidesAgainWhenItCloses()
    {
        _visibility.Set(HideReason.Fullscreen, true);
        Assert.False(_screen.Visible);

        _opener.Toggle();
        Assert.True(_screen.Visible);
        _island.CompleteExpansion();

        _opener.Toggle();
        Assert.Equal(1, _app.Returns);
        _island.CompleteCollapse();
        Assert.False(_screen.Visible);
    }

    [Fact]
    public void AfterExitNothingIsOpened()
    {
        _opener.Dispose();
        _opener.Dispose();
        _opener.Toggle();
        _opener.Open();
        Assert.Equal(IslandVisualState.Idle, _island.State);
        Assert.False(_keyboard.HasKeyboard);
    }

    // ---- real keys, on request only ---------------------------------------------------------------------------

    [Fact]
    public void ARealShortcutTakesTheKeyboardFromAnotherAppAndGivesItBack() => RunOnSta(() =>
    {
        if (string.IsNullOrEmpty(Environment.GetEnvironmentVariable("LUNAR_REAL_POINTER")))
            Assert.Skip("Presses real keys and takes the foreground. Set LUNAR_REAL_POINTER=1 to run it.");

        const string script = "Add-Type -AssemblyName System.Windows.Forms; $f = New-Object Windows.Forms.Form; $f.Text = 'Lunar shortcut test'; "
            + "$f.StartPosition = 'Manual'; $f.SetBounds(200, 520, 260, 180); $f.Controls.Add((New-Object Windows.Forms.TextBox)); $f.TopMost = $true; "
            + "$f.Add_Shown({ $f.Activate() }); [void]$f.ShowDialog()";
        using var app = Process.Start(new ProcessStartInfo("powershell.exe") { ArgumentList = { "-NoProfile", "-WindowStyle", "Hidden", "-Command", script }, UseShellExecute = false, CreateNoWindow = true })!;
        try
        {
            nint other = 0;
            Pump(() => (other = FindWindow(null, "Lunar shortcut test")) != 0, 20);
            SetForegroundWindow(other);
            var end = DateTime.UtcNow.AddSeconds(3);
            while (GetForegroundWindow() != other && DateTime.UtcNow < end)
                Thread.Sleep(20);
            if (GetForegroundWindow() != other)
                Assert.Skip("Windows did not let the stand-in app come to the front; someone is using this PC.");

            var dispatcher = Dispatcher.CurrentDispatcher;
            var island = new IslandViewModel();
            var navigation = new PageNavigationViewModel(["a", "b", "c", "d", "e", "f"]);
            var swiper = new SwiperView();
            swiper.Initialize(navigation, IslandShellView.CreatePlaceholderPages(navigation.Titles), true);
            using var shell = new IslandShellView(new EyesView(), swiper, island, true);
            var window = new IslandWindow { DataContext = island, Left = 700, Top = 10, Width = 380, Height = 320, ViewContent = shell };
            using var keys = new WindowsGlobalShortcut();
            try
            {
                var visibility = new IslandVisibility(new IslandWindowVisibility(window, island));
                visibility.Start();
                using var opener = new IslandOpener(island, visibility, new IslandWindowKeyboard(window, shell), new WindowsForegroundReturn());
                keys.Pressed += () => dispatcher.BeginInvoke(opener.Toggle);
                var registered = keys.RegisterAsync(ShortcutRules.Parse("Ctrl+Alt+Shift+F9")!, CancellationToken.None);
                Pump(() => registered.IsCompleted);
                if (registered.Result.IsFailure)
                    Assert.Skip("Another app on this PC holds the test keys.");
                Assert.Equal(other, GetForegroundWindow()); // showing the island took nothing

                Press();
                Pump(() => island.State == IslandVisualState.Expanding);
                island.CompleteExpansion();
                Pump(() => swiper.IsKeyboardFocused);
                Assert.NotEqual(other, GetForegroundWindow());

                Press();
                Pump(() => island.State == IslandVisualState.Collapsing);
                Pump(() => GetForegroundWindow() == other);
                Assert.False(window.IsActive);
            }
            finally
            {
                window.Close();
            }
        }
        finally
        {
            app.Kill();
            app.WaitForExit();
        }
    });

    private static void Press()
    {
        byte[] keys = [0x11, 0x12, 0x10, 0x78]; // Ctrl, Alt, Shift, F9
        foreach (var key in keys)
            keybd_event(key, 0, 0, 0);
        foreach (var key in keys.Reverse())
            keybd_event(key, 0, 2, 0);
    }

    private static void Pump(Func<bool> done, int seconds = 10)
    {
        var end = DateTime.UtcNow.AddSeconds(seconds);
        while (!done() && DateTime.UtcNow < end)
        {
            Dispatcher.CurrentDispatcher.Invoke(DispatcherPriority.Background, new Action(() => { }));
            Thread.Sleep(2);
        }

        Assert.True(done(), "The expected state was not reached in time.");
    }

    private static void RunOnSta(Action action)
    {
        Exception? failure = null;
        var thread = new Thread(() =>
        {
            try
            {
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

    [DllImport("user32.dll")]
    private static extern nint GetForegroundWindow();

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetForegroundWindow(nint window);

    [DllImport("user32.dll", EntryPoint = "FindWindowW", CharSet = CharSet.Unicode)]
    private static extern nint FindWindow(string? className, string windowName);

    [DllImport("user32.dll")]
    private static extern void keybd_event(byte key, byte scan, uint flags, nint extra);
}
