using System.Globalization;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Interop;
using Lunar.Application.Abstractions.System;
using Lunar.Application.Settings.Models;
using Lunar.Application.Shell.Models;
using Lunar.Application.System.Models;
using Lunar.Desktop.Features.Dock;
using Lunar.Desktop.Features.Tray;
using Lunar.Desktop.Shell;
using Xunit;
using static Lunar.Desktop.UITests.Shell.IslandLookTests;

namespace Lunar.Desktop.UITests.Features;

/// <summary>FE-80 and FE-74: the floating tray, its corner and what it shows.</summary>
public sealed class TrayPartTests
{
    private static int Px(double units) => (int)Math.Round(units * DockRig.Dpi / 96);

    [Fact]
    public void OffThereIsNothingAndOnThereIsAWindowThatNeverTakesTheKeyboard() => RunOnSta(() =>
    {
        using var rig = new TrayRig(on: false);
        rig.Start();
        Assert.Null(rig.Part.Window);
        Assert.Empty(rig.Backdrop.Watches);
        Assert.Equal((0, 0, false, null), (rig.Displays.Listeners, rig.Fullscreen.Listeners, rig.Power.Runs, rig.Minute.Pending));

        rig.Change(t => t with { Enabled = true });
        Assert.True(rig.Window.IsVisible);
        Assert.False(rig.Window.IsActive);
        Assert.True(NonActivatingWindowStyle.IsApplied(new WindowInteropHelper(rig.Window).Handle));
        Assert.True(rig.Power.Runs);

        rig.Change(t => t with { Enabled = false });
        Assert.Null(rig.Part.Window);
        Assert.Null(rig.Part.Usage);
        Assert.Equal(2, rig.Backdrop.Watches.Count);
        Assert.All(rig.Backdrop.Watches, watch => Assert.True(watch.IsDisposed));
        Assert.Empty(rig.Happened); // nothing is kept free at the lower edge
        Assert.Equal((0, 0, false, null), (rig.Displays.Listeners, rig.Fullscreen.Listeners, rig.Power.Runs, rig.Minute.Pending));
    });

    [Fact]
    public void ItStandsInTheChosenCornerAtOnceAndNotOnTheTaskbar() => RunOnSta(() =>
    {
        using var rig = new TrayRig();
        rig.Start();
        var display = rig.Displays.All[0];
        var glass = rig.GlassArea();
        Assert.Equal(display.WorkArea.Right - Px(12), glass.Right, 1.0);
        Assert.Equal(display.WorkArea.Bottom - Px(8), glass.Bottom, 1.0);

        rig.TaskbarSlides = true; // it may come at any time
        rig.Part.Arrange();
        Assert.Equal(display.Bounds.Bottom - Px(48) - Px(8), rig.GlassArea().Bottom, 2.0);

        rig.TaskbarAway = true; // the dock is there: beside it
        rig.Part.Arrange();
        Assert.Equal(display.Bounds.Bottom - Px(8), rig.GlassArea().Bottom, 1.0);

        rig.Change(t => t with { Corner = TrayCorner.UpperRight });
        glass = rig.GlassArea();
        Assert.Equal(display.WorkArea.Right - Px(12), glass.Right, 1.0);
        Assert.Equal(display.WorkArea.Y + Px(8), glass.Y, 1.0);
    });

    [Fact]
    public void TheTwoPanelsStandSideBySideOrInCornersOfTheirOwn() => RunOnSta(() =>
    {
        using var rig = new TrayRig();
        rig.Start();
        var (icons, usage) = (rig.GlassArea(), rig.GlassArea(rig.Usage));
        Assert.Equal(icons.X - Px(8), usage.Right, 2.0);
        Assert.Equal((icons.Y, icons.Bottom), (usage.Y, usage.Bottom));

        rig.Power.Tell(new PowerReading(false, 50)); // one icon more: the usage panel makes room
        DockRig.Pump();
        DockRig.Pump();
        Assert.Equal(rig.GlassArea().X - Px(8), rig.GlassArea(rig.Usage).Right, 2.0);

        var display = rig.Displays.All[0];
        rig.Change(t => t with { UsageCorner = TrayCorner.UpperRight });
        usage = rig.GlassArea(rig.Usage);
        Assert.Equal(display.WorkArea.Right - Px(12), usage.Right, 1.0);
        Assert.Equal((display.WorkArea.Y + Px(8), Px(36)), (usage.Y, usage.Height));
        Assert.Equal((true, false), (rig.Usage.IsSlim, rig.Window.IsSlim));
        Assert.Equal(Px(58), rig.GlassArea().Height, 1.0);
    });

    [Fact]
    public void AtTheUpperEdgeWindowsKeepsAStripFreeForAsLongAsAPanelIsThere() => RunOnSta(() =>
    {
        using var rig = new TrayRig();
        rig.Start();
        var high = Px(48);
        rig.Change(t => t with { Corner = TrayCorner.UpperRight });
        DockRig.Until(() => rig.Part.Settled.IsCompleted);
        Assert.Equal(["ours", "upper strip " + high], rig.Happened); // no part of Lunar may see it without knowing whose it is
        Assert.Equal(high, rig.Told!.Height);
        Assert.Equal(Visibility.Visible, rig.Window.SlimClock.Visibility);

        rig.Change(t => t with { UsageCorner = TrayCorner.UpperRight });
        rig.Fullscreen.Fill(DockRig.Main);
        DockRig.Pump();
        rig.Fullscreen.Fill(null);
        DockRig.Pump();
        rig.Change(t => t with { Corner = TrayCorner.LowerRight }); // the other one is still there
        Assert.Equal(2, rig.Happened.Count);

        rig.Change(t => t with { Usage = false });
        DockRig.Until(() => rig.Part.Settled.IsCompleted);
        Assert.Equal(["strip back", "nobody's"], rig.Happened.Skip(2));

        rig.Change(t => t with { Corner = TrayCorner.UpperRight });
        DockRig.Until(() => rig.Part.Settled.IsCompleted);
        rig.Change(t => t with { Enabled = false });
        DockRig.Until(() => rig.Part.Settled.IsCompleted);
        Assert.Null(rig.Strip.Height);
        Assert.Null(rig.Told);
    });

    [Fact]
    public void AWindowThatWindowsPushesAwayComesBack() => RunOnSta(() =>
    {
        using var rig = new TrayRig(tray: new TraySettings { Corner = TrayCorner.UpperRight, UsageCorner = TrayCorner.UpperRight });
        rig.Start();
        var before = (rig.GlassArea(), rig.GlassArea(rig.Usage));
        foreach (var window in new TrayPanelWindow[] { rig.Window, rig.Usage })
            Assert.True(SetWindowPos(new WindowInteropHelper(window).Handle, 0, (int)(window.Left * DockRig.Dpi / 96), 60, 0, 0, 0x0001 | 0x0004 | 0x0010)); // as it does when a strip is kept free
        Assert.NotEqual(before, (rig.GlassArea(), rig.GlassArea(rig.Usage)));
        DockRig.Until(() => before == (rig.GlassArea(), rig.GlassArea(rig.Usage)));
    });

    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern bool SetWindowPos(nint window, nint after, int x, int y, int width, int height, uint flags);

    [Fact]
    public void WithoutAStripThePanelIsThereAllTheSame() => RunOnSta(() =>
    {
        using var rig = new TrayRig(tray: new TraySettings { Corner = TrayCorner.UpperRight });
        rig.Strip.Refuses = true;
        rig.Start();
        DockRig.Until(() => rig.Part.Settled.IsCompleted);
        Assert.Null(rig.Told);
        Assert.True(rig.Window.IsVisible);
    });

    [Theory]
    [InlineData(96)]
    [InlineData(120)]
    [InlineData(144)]
    public void ItsPlaceIsRightAtEveryScale(int dpi)
    {
        var display = new DisplayInfo("a", true, new PixelRect(0, 0, 1920, 1080), new PixelRect(0, 0, 1920, 1080 - (dpi / 2)), dpi, dpi);
        foreach (var corner in Enum.GetValues<TrayCorner>())
        {
            var window = TrayLayout.Place(display, corner, 560, 0, taskbarAway: false, taskbarSlides: false);
            var glass = TrayLayout.Glass(display, window, corner, 300, 58);
            Assert.True(glass.X >= 0 && glass.Right <= display.WorkArea.Right && glass.Y >= 0 && glass.Bottom <= display.WorkArea.Bottom);
            Assert.Equal(300 * dpi / 96, glass.Width, 1.0);
        }
    }

    [Fact]
    public void ItGoesAwayForAFullScreenAppAndForTheOpenIsland() => RunOnSta(() =>
    {
        using var rig = new TrayRig(tray: new TraySettings { Corner = TrayCorner.UpperRight });
        rig.Start();
        rig.Fullscreen.Fill(DockRig.Main);
        DockRig.Pump();
        Assert.False(rig.Window.IsVisible);
        Assert.Equal((false, null), (rig.Power.Runs, rig.Minute.Pending)); // nothing runs for what nobody sees
        rig.Fullscreen.Fill(null);
        DockRig.Pump();
        Assert.True(rig.Window.IsVisible);

        var glass = rig.GlassArea();
        rig.Island = new PixelRect(glass.X - 500, 0, 520, 400);
        rig.Part.Arrange();
        Assert.False(rig.Window.IsVisible);
        rig.Island = new PixelRect(glass.X - 500, 0, 490, 400);
        rig.Part.Arrange();
        Assert.True(rig.Window.IsVisible);
    });

    [Fact]
    public void TheDockLeavesRoomForIt() => RunOnSta(() =>
    {
        using var rig = new TrayRig();
        var told = 0;
        rig.Part.WidthChanged += () => told++;
        rig.Start();
        Assert.True(told > 0);
        var beside = rig.Part.BesideDock;
        Assert.Equal(rig.Window.Glass.ActualWidth + TrayLayout.Gap + rig.Usage.Glass.ActualWidth + TrayLayout.Beside, beside);

        var display = DockRig.Display("a", 96);
        var full = (DockLayout.Capacity(display, beside) * 48) + 10 + (2 * DockLayout.Room); // with the room for icons that grow
        var place = DockLayout.Place(display, full, beside, overTaskbar: false);
        var edge = display.Bounds.X;
        Assert.True(place.X >= edge && place.Right <= display.Bounds.Right - beside + 1, $"{place} beside {beside}"); // it went left of the middle
        Assert.True(place.X - edge < (1920 - place.Width) / 2);
        Assert.Equal((1920 - 400) / 2, DockLayout.Place(display, 400, beside, overTaskbar: false).X - edge); // a short one stays in the middle
        Assert.True(DockLayout.Capacity(display, beside) < DockLayout.Capacity(display));

        rig.Change(t => t with { Corner = TrayCorner.UpperRight });
        Assert.Equal(rig.Usage.Glass.ActualWidth + TrayLayout.Beside, rig.Part.BesideDock);
        rig.Change(t => t with { UsageCorner = TrayCorner.UpperRight });
        Assert.Equal(0, rig.Part.BesideDock);
        rig.Change(t => t with { UsageCorner = TrayCorner.LowerRight });
        rig.Change(t => t with { Corner = TrayCorner.LowerRight });
        rig.Change(t => t with { Enabled = false });
        Assert.Equal(0, rig.Part.BesideDock);
    });

    [Fact]
    public void AnotherTransparencyIsShownAtOnceAndHighContrastIsSolid() => RunOnSta(() =>
    {
        using var rig = new TrayRig();
        rig.Start();
        rig.Change(t => t with { Transparency = 85 });
        Assert.Equal(85, rig.Window.Glass.Transparency);

        using var contrast = new TrayRig(highContrast: true);
        contrast.Start();
        Assert.False(contrast.Window.Glass.ShowsGlass);
        Assert.Null(contrast.Backdrop.Watches[0].Area);
    });

    [Fact]
    public void WithoutWifiOrABatteryThereIsNoEmptyPlace() => RunOnSta(() =>
    {
        using var rig = new TrayRig();
        rig.Wifi.State = WifiState.Unknown with { Capability = CapabilityStatus.Unavailable };
        rig.Start();
        Assert.Equal((Visibility.Collapsed, Visibility.Collapsed), (rig.Window.WifiButton.Visibility, rig.Window.BatteryButton.Visibility));
        var small = rig.Window.Glass.ActualWidth;

        rig.Power.Tell(new PowerReading(false, 50));
        DockRig.Pump();
        Assert.Equal(Visibility.Visible, rig.Window.BatteryButton.Visibility);
        Assert.Equal("Battery: 50%", AutomationProperties.GetName(rig.Window.BatteryButton));
        Assert.Equal(9, rig.Window.Charge.Width);
        Assert.True(rig.Window.Glass.ActualWidth > small + 50);
        rig.Power.Tell(new PowerReading(true, 51));
        DockRig.Pump();
        Assert.Equal("Battery: 51%, plugged in", AutomationProperties.GetName(rig.Window.BatteryButton));
    });

    [Fact]
    public void WifiIsToldInWordsAndFollowed() => RunOnSta(() =>
    {
        using var rig = new TrayRig();
        rig.Start();
        Assert.Equal("Wi-Fi is on, but not connected", AutomationProperties.GetName(rig.Window.WifiButton));
        rig.Wifi.SetEnabledAsync(false, CancellationToken.None).GetAwaiter().GetResult();
        DockRig.Pump();
        Assert.Equal("Wi-Fi is off", AutomationProperties.GetName(rig.Window.WifiButton));
        rig.Wifi.State = rig.Wifi.State with { Connectivity = WifiConnectivity.Connected };
        rig.Wifi.SetEnabledAsync(true, CancellationToken.None).GetAwaiter().GetResult();
        DockRig.Pump();
        Assert.Equal("Wi-Fi is connected", AutomationProperties.GetName(rig.Window.WifiButton));
    });

    [Fact]
    public void TheClockGoesOnWithTheMinute() => RunOnSta(() =>
    {
        using var rig = new TrayRig();
        rig.Start();
        Assert.Equal(("9:05 AM", "Sat, Jan 2"), (rig.Model.TimeText.Replace('\u202f', ' '), rig.Model.DateText));
        Assert.InRange(rig.Minute.Delay!.Value.TotalSeconds, 29.9, 30.1);
        rig.Clock.LocalNow = rig.Clock.LocalNow.AddHours(15);
        rig.Clock.Culture = CultureInfo.GetCultureInfo("id-ID");
        rig.Minute.Fire();
        Assert.Equal(("00.05", "Min, 3 Jan"), (rig.Model.TimeText, rig.Model.DateText));
        Assert.Contains("2027", AutomationProperties.GetName(rig.Window.ClockButton), StringComparison.Ordinal);
    });

    [Fact]
    public void AClickOpensThePageOfTheIslandOrTheOneOfWindows() => RunOnSta(() =>
    {
        using var rig = new TrayRig { HasSystemPage = true };
        rig.Start();
        rig.Model.WifiCommand.Execute(null);
        rig.Model.ClockCommand.Execute(null);
        Assert.Equal(2, rig.PagesOpened);
        Assert.Empty(rig.WindowsSettings.Opened);

        rig.HasSystemPage = false;
        foreach (var command in new[] { rig.Model.WifiCommand, rig.Model.ClockCommand, rig.Model.BatteryCommand })
        {
            command.Execute(null);
            DockRig.Until(() => rig.Model.Settled.IsCompleted);
        }

        Assert.Equal([SettingsPage.Wifi, SettingsPage.DateAndTime, SettingsPage.Power], rig.WindowsSettings.Opened);
    });

    [Fact]
    public void TheIconsOfOtherAppsAreOneClickAwayAndAFailureIsSaid() => RunOnSta(() =>
    {
        using var rig = new TrayRig();
        rig.Start();
        rig.Window.IconsButton.Command.Execute(null);
        DockRig.Until(() => rig.Panels.Icons == 1 && rig.Model.Settled.IsCompleted);
        DockRig.Pump();
        Assert.Null(rig.Model.Problem);

        rig.Panels.Refuses = true;
        rig.Window.IconsButton.Command.Execute(null);
        DockRig.Until(() => rig.Model.HasProblem);
        Assert.Contains("Win + B", rig.Model.Problem, StringComparison.Ordinal);
        rig.Forget.Fire();
        Assert.False(rig.Model.HasProblem);
    });
}
