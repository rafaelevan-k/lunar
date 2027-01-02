using System.Windows;
using System.Windows.Automation;
using System.Windows.Interop;
using System.Windows.Media;
using Lunar.Application.Settings.Models;
using Lunar.Application.Shell.Models;
using Lunar.Desktop.Features.Dock;
using Lunar.Desktop.Shell;
using Xunit;
using static Lunar.Desktop.UITests.Shell.IslandLookTests;

namespace Lunar.Desktop.UITests.Features;

/// <summary>FE-71, ADR-0049: the dock's window, its switch, its place and its glass, over fakes of Windows.</summary>
public sealed class DockPartTests
{
    private static string Strip => $"strip {Math.Ceiling(70 * DockRig.Dpi / 96.0)}";

    [Fact]
    public void WhileItIsOffThereIsNothing() => RunOnSta(() =>
    {
        using var rig = new DockRig(on: false);
        rig.Start();

        Assert.Null(rig.Part.Window);
        Assert.Empty(rig.Happened);
        Assert.Empty(rig.Backdrop.Watches);
        Assert.Equal(0, rig.Displays.Listeners + rig.Fullscreen.Listeners);
    });

    [Fact]
    public void TheSwitchWorksAtOnceInBothDirections() => RunOnSta(() =>
    {
        using var rig = new DockRig(on: false);
        rig.Start();

        rig.Change(s => s with { Dock = s.Dock with { Enabled = true } });
        Assert.True(rig.Window.IsVisible);
        DockRig.Until(() => rig.Strip.Height is not null);
        Assert.Equal(["prepare", "taskbar away", Strip], rig.Happened);
        var watch = Assert.Single(rig.Backdrop.Watches);
        Assert.NotNull(watch.Area);

        rig.Happened.Clear();
        rig.Change(s => s with { Dock = s.Dock with { Enabled = false } });
        Assert.Null(rig.Part.Window);
        Assert.Equal(["strip back", "taskbar back"], rig.Happened);
        Assert.True(watch.IsDisposed);
        Assert.Equal(0, rig.Displays.Listeners + rig.Fullscreen.Listeners);
    });

    [Fact]
    public void SwitchedOffItsWindowAndItsRowAreGoneFromMemoryToo() => RunOnSta(() => // FE-79
    {
        DockRig.WakeAccessibility();
        using var rig = new DockRig();
        rig.Start();
        rig.Open(new Lunar.Application.Dock.AppWindow(1, "a", "", false, false));
        var (window, model) = Remember(rig);
        var gone = 0;
        rig.Part.Gone += () => gone++;
        rig.Change(s => s with { Dock = s.Dock with { Enabled = false } });
        Assert.Equal(1, gone);
        rig.Backdrop.Watches.Clear(); // the stand-in remembers whom it told
        Assert.True(DockRig.IsGone(window), "the window is still held");
        Assert.True(DockRig.IsGone(model), "the row is still held");

        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
        static (WeakReference, WeakReference) Remember(DockRig rig) => (new WeakReference(rig.Window), new WeakReference(rig.Model));
    });

    [Theory]
    [InlineData(96)]
    [InlineData(120)]
    [InlineData(144)]
    public void ItStandsInTheMiddleOfTheLowerEdgeAtAnyScale(int dpi)
    {
        var display = DockRig.Display(DockRig.Main, dpi);
        var place = DockLayout.Place(display, 500, 0, overTaskbar: false);

        Assert.Equal(display.Bounds.Bottom, place.Bottom);
        Assert.InRange(place.X + (place.Width / 2.0) - (display.Bounds.X + (display.Bounds.Width / 2.0)), -1, 1);
        Assert.Equal(Math.Round(500 * dpi / 96.0), place.Width);
        // The glass and the space around it fit into the strip.
        Assert.Equal(Math.Ceiling(70 * dpi / 96.0), DockLayout.StripHeight(display));
        Assert.Equal(display.WorkArea.Bottom, DockLayout.Place(display, 500, 0, overTaskbar: true).Bottom);
    }

    [Fact]
    public void ATaskbarThatStaysIsNotCovered() => RunOnSta(() =>
    {
        using var rig = new DockRig();
        rig.Taskbar.Refuses = true;
        rig.Start();

        Assert.Null(rig.Strip.Height);
        Assert.Equal(1080 - 48, Bottom(rig.Window), 1.0);
    });

    [Fact]
    public void WhenWindowsWantsItsTaskbarTheDockMovesAboveIt() => RunOnSta(() =>
    {
        using var rig = new DockRig();
        rig.Start();
        DockRig.Until(() => rig.Strip.Height is not null);
        Assert.Equal(1080, Bottom(rig.Window), 1.0);

        rig.Taskbar.ComeBack();
        DockRig.Until(() => rig.Strip.Height is null);
        Assert.Equal(1080 - 48, Bottom(rig.Window), 1.0);
    });

    [Fact]
    public void AnAppThatFillsTheDisplayIsNotCoveredAndNothingIsReadMeanwhile() => RunOnSta(() =>
    {
        using var rig = new DockRig();
        rig.Start();
        rig.Fullscreen.Fill("another display");
        Assert.True(rig.Window.IsVisible);

        rig.Fullscreen.Fill(DockRig.Main);
        Assert.False(rig.Window.IsVisible);
        Assert.Null(rig.Backdrop.Watches[0].Area);

        rig.Fullscreen.Fill(null);
        DockRig.Pump();
        Assert.True(rig.Window.IsVisible);
        Assert.NotNull(rig.Backdrop.Watches[0].Area);
    });

    [Fact]
    public void ItFollowsAChangedDisplayAndReservesOnlyWhatIsNew() => RunOnSta(() =>
    {
        using var rig = new DockRig();
        rig.Start();
        DockRig.Until(() => rig.Strip.Height is not null);
        rig.Happened.Clear();
        rig.Displays.Raise(); // Windows tells about the strip itself this way
        DockRig.Pump();
        Assert.Empty(rig.Happened);

        rig.Displays.All = [DockRig.Display(DockRig.Main, null, 1280, 720)];
        rig.Displays.Raise();
        DockRig.Until(() => rig.Happened.Count >= 2);
        Assert.Equal(["taskbar away", Strip], rig.Happened); // the taskbar has another place too
        Assert.Equal(720, Bottom(rig.Window), 1.0);
        Assert.Equal(-20000 + 640, (rig.Window.Left + (rig.Window.ActualWidth / 2)) * DockRig.Dpi / 96, 1.0);
    });

    // FE-77: the dock stands on one display; on the others the Windows taskbar stays within reach.
    private const string Second = "second";

    private static DisplayInfo SecondDisplay(int? dpi = null) => DockRig.Display(Second, dpi, 1280, 720, x: -18080, main: false);

    private static LunarSettings On(LunarSettings settings, string? display) => settings with { Island = settings.Island with { PreferredMonitorId = display } };

    [Fact]
    public void ItStandsOnTheDisplayOfLunarAndOnlyThereTheTaskbarIsKeptAway() => RunOnSta(() =>
    {
        using var rig = new DockRig(settings: On(LunarSettings.Defaults, Second));
        rig.Displays.All = [DockRig.Display(DockRig.Main), SecondDisplay()];
        rig.Start();
        DockRig.Until(() => rig.Strip.Height is not null);

        Assert.Equal(SecondDisplay().Bounds, rig.Taskbar.From);
        Assert.Equal(720, Bottom(rig.Window), 1.0);
        Assert.Equal(-18080 + 640, Middle(rig.Window), 1.0);

        rig.Happened.Clear();
        rig.Change(s => On(s, null));
        DockRig.Until(() => rig.Happened.Count == 2);
        Assert.Equal(["taskbar away", Strip], rig.Happened);
        Assert.Equal(DockRig.Display(DockRig.Main).Bounds, rig.Taskbar.From);
        Assert.Equal(-20000 + 960, Middle(rig.Window), 1.0);
    });

    [Fact]
    public void RemovingItsDisplayBringsItToTheMainOneAndConnectingItAgainBringsItBack() => RunOnSta(() =>
    {
        using var rig = new DockRig(settings: On(LunarSettings.Defaults, Second));
        var main = DockRig.Display(DockRig.Main);
        rig.Displays.All = [main, SecondDisplay()];
        rig.Start();
        DockRig.Until(() => rig.Strip.Height is not null);

        for (var round = 0; round < 3; round++)
        {
            rig.Happened.Clear();
            rig.Displays.All = [main];
            rig.Displays.Raise();
            rig.Displays.Raise(); // Windows says it more than once
            DockRig.Until(() => rig.Happened.Count >= 2);
            DockRig.Pump();
            Assert.Equal(["taskbar away", Strip], rig.Happened);
            Assert.Equal(main.Bounds, rig.Taskbar.From);
            Assert.Equal(-20000 + 960, Middle(rig.Window), 1.0);
            Assert.True(rig.Window.IsVisible);

            rig.Happened.Clear();
            rig.Displays.All = [main, SecondDisplay()];
            rig.Displays.Raise();
            DockRig.Until(() => rig.Happened.Count >= 2);
            Assert.Equal(SecondDisplay().Bounds, rig.Taskbar.From);
            Assert.Equal(-18080 + 640, Middle(rig.Window), 1.0);
        }
    });

    [Fact]
    public void ATaskbarThatStaysOnTheNewDisplayIsNotCovered() => RunOnSta(() =>
    {
        using var rig = new DockRig();
        rig.Displays.All = [DockRig.Display(DockRig.Main), SecondDisplay()];
        rig.Start();
        DockRig.Until(() => rig.Strip.Height is not null);

        rig.Taskbar.Refuses = true;
        rig.Change(s => On(s, Second));
        DockRig.Until(() => !rig.Taskbar.IsAway);
        DockRig.Pump();
        Assert.Equal(720 - 48, Bottom(rig.Window), 1.0);
    });

    [Fact]
    public void OnlyAnAppThatFillsTheDisplayOfTheDockHidesItAlsoAfterAMove() => RunOnSta(() =>
    {
        using var rig = new DockRig();
        rig.Displays.All = [DockRig.Display(DockRig.Main), SecondDisplay()];
        rig.Start();
        rig.Fullscreen.Fill(Second);
        Assert.True(rig.Window.IsVisible);

        rig.Change(s => On(s, Second));
        DockRig.Until(() => !rig.Window.IsVisible);
        rig.Change(s => On(s, null));
        DockRig.Until(() => rig.Window.IsVisible);
    });

    [Fact]
    public void OnADisplayWithAnotherScaleItIsPlacedAgainOnceWindowsHasMovedIt() => RunOnSta(() =>
    {
        using var rig = new DockRig();
        rig.Start();
        DockRig.Until(() => rig.Strip.Height is not null);
        var (left, top, width) = (rig.Window.Left, rig.Window.Top, rig.Window.ActualWidth);

        // What Windows does when a window comes to such a display: it moves and sizes the window itself.
        rig.Window.Left = left + 300;
        rig.Window.Top = top - 90;
        rig.Window.PlaceAgain(); // what its DpiChanged calls; this test run has one scale only
        DockRig.Pump();

        Assert.Equal(width, rig.Window.ActualWidth);
        Assert.Equal(left, rig.Window.Left, 0.5); // less than a pixel is no other place
        Assert.Equal(top, rig.Window.Top, 0.5);
    });

    private static double Middle(Window window) => (window.Left + (window.ActualWidth / 2)) * DockRig.Dpi / 96;

    [Fact]
    public void TheGlassFollowsTheSliderAndIsSolidWhenWindowsSaysSo() => RunOnSta(() =>
    {
        using var rig = new DockRig();
        rig.Start();
        DockRig.Until(() => rig.Window.Glass.ShowsGlass);
        var watch = rig.Backdrop.Watches[0];
        var blur = watch.Blur;

        rig.Change(s => s with { Dock = s.Dock with { Transparency = 100 } });
        Assert.Equal(100, rig.Window.Glass.Transparency);
        Assert.True(watch.Blur < blur);

        rig.Theme.TransparencyEffects = false;
        rig.Theme.Raise();
        Assert.False(rig.Window.Glass.ShowsGlass);
        Assert.Null(watch.Area); // and the screen is not read

        rig.Theme.TransparencyEffects = true;
        rig.Theme.Raise();
        DockRig.Until(() => rig.Window.Glass.ShowsGlass);
    });

    [Fact]
    public void InHighContrastItIsSolidFromTheStart() => RunOnSta(() =>
    {
        using var rig = new DockRig(highContrast: true);
        rig.Start();
        Assert.False(rig.Window.Glass.ShowsGlass);
        Assert.Null(rig.Backdrop.Watches[0].Area);
    });

    [Fact]
    public void ItNeverTakesTheKeyboardByItselfAndHasNames() => RunOnSta(() =>
    {
        using var rig = new DockRig();
        rig.Start();
        Assert.False(rig.Window.IsActive);
        Assert.True(NonActivatingWindowStyle.IsApplied(new WindowInteropHelper(rig.Window).Handle));
        Assert.False(rig.Window.ShowInTaskbar);
        Assert.NotEqual(string.Empty, AutomationProperties.GetName(rig.Window));
        var start = rig.Window.ButtonOf(rig.Model.Places[0])!;
        Assert.NotEqual(string.Empty, AutomationProperties.GetName(start));

        start.Command.Execute(null);
        DockRig.Until(() => rig.Panels.Starts == 1);
    });

    private static double Bottom(Window window) => (window.Top + window.ActualHeight) * VisualTreeHelper.GetDpi(window).DpiScaleY;
}
