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
        Assert.True(rig.Backdrop.Watches.Single().IsDisposed);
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

    [Theory]
    [InlineData(96)]
    [InlineData(120)]
    [InlineData(144)]
    public void ItsPlaceIsRightAtEveryScale(int dpi)
    {
        var display = new DisplayInfo("a", true, new PixelRect(0, 0, 1920, 1080), new PixelRect(0, 0, 1920, 1080 - (dpi / 2)), dpi, dpi);
        foreach (var corner in Enum.GetValues<TrayCorner>())
        {
            var window = TrayLayout.Place(display, corner, taskbarAway: false, taskbarSlides: false);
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
        Assert.Equal(rig.Window.Glass.ActualWidth + TrayLayout.Beside, beside);

        var display = DockRig.Display("a", 96);
        var dock = (DockLayout.Capacity(display, beside) * 48) + 10;
        Assert.True((1920 - dock) / 2 > beside + DockLayout.Room - 1); // also when its icons grow
        Assert.True(DockLayout.Capacity(display, beside) < DockLayout.Capacity(display));

        rig.Change(t => t with { Corner = TrayCorner.UpperRight });
        Assert.Equal(0, rig.Part.BesideDock);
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
