using System.Globalization;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using Lunar.Application.Abstractions.System;
using Lunar.Application.Settings.Models;
using Lunar.Application.Shell.Models;
using Lunar.Application.System.Models;
using Lunar.Desktop.Features.Tray;
using Lunar.Desktop.Shell;
using Xunit;
using static Lunar.Desktop.UITests.Shell.IslandLookTests;

namespace Lunar.Desktop.UITests.Features;

/// <summary>FE-83 and FE-84: the panels that open from the icons of the tray.</summary>
public sealed class TrayFlyoutTests
{
    private static IEnumerable<T> In<T>(DependencyObject root)
        where T : DependencyObject
    {
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
        {
            var child = VisualTreeHelper.GetChild(root, i);
            if (child is T found)
                yield return found;
            foreach (var below in In<T>(child))
                yield return below;
        }
    }

    private static TrayRig Ready(TrayCorner corner = TrayCorner.LowerRight)
    {
        var rig = new TrayRig(tray: new TraySettings { BrowserDownloads = true, Corner = corner });
        rig.Start();
        rig.Power.Tell(new PowerReading(false, 62));
        DockRig.Pump();
        return rig;
    }

    private static Button Icon(TrayRig rig, TrayFlyout flyout) => (Button)rig.Window.IconOf(flyout);

    public static TheoryData<int> Flyouts => [.. Enum.GetValues<TrayFlyout>().Select(f => (int)f)];

    [Theory]
    [MemberData(nameof(Flyouts))]
    public void EachIconOpensItsPanelAndClosesItAgain(int which) => RunOnSta(() =>
    {
        var flyout = (TrayFlyout)which;
        using var rig = Ready();
        var icon = Icon(rig, flyout);
        Assert.True(icon.IsVisible);
        Assert.False(rig.Clicks.Runs); // clicks are nobody's business while no panel is open
        icon.Command.Execute(null);
        DockRig.Pump();
        Assert.Equal(flyout, rig.Model.OpenFlyout);
        Assert.True(Lunar.Desktop.Controls.SwitchState.GetIsOn(icon));
        Assert.True(rig.Clicks.Runs);
        var window = rig.Flyout;
        Assert.False(window.IsActive);
        Assert.True(NonActivatingWindowStyle.IsApplied(new WindowInteropHelper(window).Handle));
        Assert.True(window.Glass.ActualHeight is > 50 and < TrayLayout.FlyoutWindowHeight - 20, $"{window.Glass.ActualHeight}");
        DockRig.Until(() => window.Opacity == 1);

        var on = TrayFlyouts.On(icon);
        rig.ClickAt(on.X + 2, on.Y + 2, onLunar: true); // the watcher tells it too, and must not close what the icon is about to close
        Assert.NotNull(rig.Part.Flyout);
        icon.Command.Execute(null);
        DockRig.Pump();
        Assert.Null(rig.Part.Flyout);
        Assert.Null(rig.Model.OpenFlyout);
        Assert.False(rig.Clicks.Runs);
        Assert.Empty(rig.WindowsSettings.Opened);
    });

    [Fact]
    public void OnlyOneIsOpenAndAClickElsewhereClosesIt() => RunOnSta(() =>
    {
        using var rig = Ready();
        rig.Model.WifiCommand.Execute(null);
        var first = rig.Flyout;
        rig.Model.VolumeCommand.Execute(null);
        DockRig.Pump();
        Assert.NotSame(first, rig.Flyout);
        Assert.False(first.IsVisible);
        Assert.True(rig.Clicks.Runs);

        var glass = TrayFlyouts.On(rig.Flyout.Glass);
        rig.ClickAt(glass.X + 20, glass.Y + 20, onLunar: true);
        Assert.NotNull(rig.Part.Flyout);
        rig.ClickAt(glass.X - 60, glass.Y - 60, onLunar: true); // the island or the dock: also somewhere else
        Assert.Null(rig.Part.Flyout);
    });

    [Theory]
    [InlineData(TrayCorner.LowerRight)]
    [InlineData(TrayCorner.UpperRight)]
    public void ItStandsAtItsIconAndStaysOnTheDisplay(TrayCorner corner) => RunOnSta(() =>
    {
        using var rig = Ready(corner);
        foreach (var flyout in Enum.GetValues<TrayFlyout>())
        {
            Icon(rig, flyout).Command.Execute(null);
            DockRig.Pump();
            var (glass, tray, icon) = (TrayFlyouts.On(rig.Flyout.Glass), rig.GlassArea(), TrayFlyouts.On(Icon(rig, flyout)));
            var gap = corner == TrayCorner.UpperRight ? glass.Y - tray.Bottom : tray.Y - glass.Bottom;
            Assert.Equal(8 * DockRig.Dpi / 96.0, gap, 2.0);
            Assert.True(glass.Right <= rig.Displays.All[0].Bounds.Right && glass.X < icon.X && glass.Right > icon.Right, $"{flyout}: {glass} for {icon}");
        }
    });

    [Fact]
    public void ItGoesWithTheTray() => RunOnSta(() =>
    {
        using var rig = Ready();
        foreach (var away in new Action[]
        {
            () => rig.Fullscreen.Fill(DockRig.Main),
            () => rig.Change(t => t with { Corner = TrayCorner.UpperRight }),
            () => rig.Model.TrayIconsCommand.Execute(null),
            () => rig.Model.WifiSettingsCommand.Execute(null),
            () => rig.Change(t => t with { Enabled = false })
        })
        {
            rig.Model.ClockCommand.Execute(null);
            Assert.NotNull(rig.Part.Flyout);
            away();
            DockRig.Pump();
            Assert.Null(rig.Part.Flyout);
            Assert.False(rig.Clicks.Runs);
            rig.Fullscreen.Fill(null);
            DockRig.Pump();
        }

        Assert.Equal(0, rig.Volume.ObserverCount); // nothing of the tray listens any more
    });

    [Fact]
    public void AClosedPanelIsGoneFromMemory() => RunOnSta(() =>
    {
        DockRig.WakeAccessibility();
        using var rig = Ready();
        List<WeakReference> closed = [];
        foreach (var flyout in Enum.GetValues<TrayFlyout>())
            closed.Add(OpenAndClose(rig, flyout));
        rig.Backdrop.Watches.Clear(); // the stand-in remembers whom it told
        Assert.All(closed, window => Assert.True(DockRig.IsGone(window), $"panel {closed.IndexOf(window)} is still held"));

        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
        static WeakReference OpenAndClose(TrayRig rig, TrayFlyout flyout)
        {
            Icon(rig, flyout).Command.Execute(null);
            DockRig.Pump();
            var window = new WeakReference(rig.Flyout);
            DockRig.Until(() => rig.Flyout.Opacity == 1);
            Icon(rig, flyout).Command.Execute(null);
            DockRig.Pump();
            return window;
        }
    });

    [Fact]
    public void TheSliderAndMuteSetTheSoundAndFollowChangesFromElsewhere() => RunOnSta(() =>
    {
        using var rig = Ready();
        Assert.Equal("Volume: 50%", AutomationProperties.GetName(rig.Window.VolumeButton));
        rig.Model.VolumeCommand.Execute(null);
        DockRig.Pump();
        var slider = In<Slider>(rig.Flyout).Single();
        Assert.Equal(50, slider.Value);
        slider.Value = 80;
        DockRig.Until(() => Math.Abs(rig.Volume.State.Scalar - 0.8f) < 0.001);
        Assert.Equal("\uE995", rig.Model.VolumeGlyph);

        rig.Volume.SetVolumeAsync(0.2f, CancellationToken.None).GetAwaiter().GetResult(); // a key of the keyboard
        DockRig.Until(() => slider.Value == 20);
        Assert.Equal("\uE993", rig.Model.VolumeGlyph);
        rig.Model.Controls.ToggleMuteCommand.Execute(null);
        DockRig.Until(() => rig.Volume.State.IsMuted);
        DockRig.Pump();
        Assert.Equal(("\uE74F", "Volume: Muted"), (rig.Model.VolumeGlyph, AutomationProperties.GetName(rig.Window.VolumeButton)));
    });

    [Fact]
    public void TheBatteryIsToldInWords() => RunOnSta(() =>
    {
        using var rig = Ready();
        rig.Model.BatteryCommand.Execute(null);
        DockRig.Pump();
        string[] Words() => [.. In<TextBlock>(rig.Flyout).Where(t => t.IsVisible).Select(t => t.Text)];
        Assert.Contains("62%", Words());
        Assert.Contains("On battery", Words());
        rig.Power.Tell(new PowerReading(true, 63));
        DockRig.Pump();
        Assert.Contains("63%", Words());
        Assert.Contains("Plugged in", Words());
    });

    [Fact]
    public void WifiIsSwitchedHere() => RunOnSta(() =>
    {
        using var rig = Ready();
        rig.Model.WifiCommand.Execute(null);
        DockRig.Pump();
        var toggle = In<Button>(rig.Flyout).First();
        Assert.True(Lunar.Desktop.Controls.SwitchState.GetIsOn(toggle));
        toggle.Command.Execute(null);
        DockRig.Until(() => rig.Wifi.State.Radio == RadioState.Disabled && !Lunar.Desktop.Controls.SwitchState.GetIsOn(toggle));
        Assert.True(rig.Model.IsWifiOff);
    });

    [Fact]
    public void NetworksAreReadOnlyWhileThePanelIsOpen() => RunOnSta(() =>
    {
        using var rig = Ready();
        rig.Networks.Found = [new("Home", 80, true, true, true), new("Cafe", 40, false, false, true), .. Enumerable.Range(1, 9).Select(i => new WifiNetwork("N" + i, 20, true, false, false))];
        Assert.Equal(0, rig.Networks.Reads);
        rig.Model.WifiCommand.Execute(null);
        DockRig.Until(() => rig.Model.Networks.Rows.Count > 0);
        DockRig.Pump();
        Assert.Equal(6, rig.Model.Networks.Rows.Count);
        Assert.Equal(["Home, connected", "Cafe, saved, signal 40%", "N1, signal 20%. Opens the networks of Windows"], rig.Model.Networks.Rows.Take(3).Select(r => r.AccessibleName));
        Assert.Equal(["\uE701", "\uE873", "\uE872"], rig.Model.Networks.Rows.Take(3).Select(r => r.Glyph));
        Assert.Equal(1, rig.Networks.Scans);
        Assert.Contains(In<TextBlock>(rig.Flyout), t => t.Text == "Cafe");
        DockRig.Until(() => rig.Networks.Reads >= 2); // what Windows found meanwhile

        rig.Model.WifiCommand.Execute(null);
        Assert.Empty(rig.Model.Networks.Rows); // no name is kept
        DockRig.Until(() => rig.Model.Networks.Settled.IsCompleted); // and nothing is read any more
    });

    [Fact]
    public void ASavedNetworkIsJoinedHereAndANewOneInWindows() => RunOnSta(() =>
    {
        using var rig = Ready();
        rig.Networks.Found = [new("Home", 80, true, false, true), new("New", 40, true, false, false)];
        rig.Model.WifiCommand.Execute(null);
        DockRig.Until(() => rig.Model.Networks.Rows.Count == 2);
        rig.Model.Networks.Rows[0].Command.Execute(null);
        Assert.Equal("Home", rig.Networks.Joined);
        Assert.True(rig.Model.Networks.Rows[0].IsJoining);
        rig.Networks.Joining!.SetResult(Lunar.Domain.Shared.Result.Failure(new(Lunar.Domain.Shared.ErrorCode.Timeout, "no")));
        DockRig.Until(() => rig.Model.Networks.Problem is not null);
        Assert.NotNull(rig.Part.Flyout);

        rig.Model.Networks.Rows[1].Command.Execute(null);
        DockRig.Until(() => rig.Model.Settled.IsCompleted);
        Assert.Equal([SettingsPage.AvailableNetworks], rig.WindowsSettings.Opened);
        Assert.Null(rig.Part.Flyout);
    });

    [Fact]
    public void WithoutNetworksItIsSaidWhy() => RunOnSta(() =>
    {
        using var rig = Ready();
        rig.Networks.Refusal = Lunar.Domain.Shared.ErrorCode.AccessDenied;
        rig.Model.WifiCommand.Execute(null);
        DockRig.Until(() => rig.Model.Networks.IsDenied);
        Assert.Contains("location", rig.Model.Networks.Note, StringComparison.Ordinal);
        rig.Model.Networks.AllowCommand.Execute(null);
        DockRig.Until(() => rig.Model.Settled.IsCompleted);
        Assert.Equal([SettingsPage.Location], rig.WindowsSettings.Opened);

        rig.Networks.Refusal = null;
        rig.Model.WifiCommand.Execute(null);
        Assert.Equal("Looking for networks\u2026", rig.Model.Networks.Note);
        DockRig.Until(() => rig.Model.Networks.Note == "No network is in reach.");
    });

    [Fact]
    public void TheBluetoothIconBecomesTheConnectedDevice() => RunOnSta(() =>
    {
        using var rig = Ready();
        string Name() => AutomationProperties.GetName(rig.Window.BluetoothButton);
        Assert.True(rig.Devices.Runs);
        Assert.True(rig.Window.BluetoothButton.IsVisible);
        Assert.Equal(("Bluetooth is on, nothing is connected", "\uE702"), (Name(), rig.Window.BluetoothGlyph.Text));
        rig.Devices.Tell(new ConnectedDevice("My buds", DeviceKind.Headphones, 70), new ConnectedDevice(null, DeviceKind.Mouse, null));
        DockRig.Pump();
        Assert.Equal(("Bluetooth: My buds is connected, battery 70%", "\uE7F6", "70%"), (Name(), rig.Window.BluetoothGlyph.Text, rig.Model.Bluetooth.BatteryText));

        rig.Model.BluetoothCommand.Execute(null);
        DockRig.Pump();
        string[] words = [.. In<TextBlock>(rig.Flyout).Where(t => t.IsVisible).Select(t => t.Text)];
        Assert.Contains("My buds", words);
        Assert.Contains("70%", words);
        Assert.Contains("Mouse", words); // one without a name
        rig.Devices.Tell(new ConnectedDevice(null, DeviceKind.Mouse, null));
        DockRig.Pump();
        Assert.Equal(("Bluetooth: Mouse is connected", "\uE962", false), (Name(), rig.Window.BluetoothGlyph.Text, rig.Model.Bluetooth.HasBattery));

        In<Button>(rig.Flyout).First().Command.Execute(null);
        DockRig.Until(() => rig.Bluetooth.State.Radio == RadioState.Disabled);
        rig.Devices.Tell();
        DockRig.Pump();
        Assert.Equal("Bluetooth is off", Name());

        rig.Fullscreen.Fill(DockRig.Main);
        DockRig.Pump();
        Assert.False(rig.Devices.Runs);
    });

    [Fact]
    public void WithoutBluetoothThereIsNoIcon() => RunOnSta(() =>
    {
        using var rig = new TrayRig();
        rig.Bluetooth.State = new BluetoothState(CapabilityStatus.Unavailable, RadioState.Unavailable, false);
        rig.Start();
        Assert.False(rig.Window.BluetoothButton.IsVisible);
    });

    [Fact]
    public void EveryPanelHasAWayToWindowsSettings() => RunOnSta(() =>
    {
        using var rig = Ready();
        foreach (var command in new[] { rig.Model.WifiSettingsCommand, rig.Model.BluetoothSettingsCommand, rig.Model.VolumeSettingsCommand, rig.Model.BatterySettingsCommand, rig.Model.ClockSettingsCommand })
        {
            command.Execute(null);
            DockRig.Until(() => rig.Model.Settled.IsCompleted);
        }

        Assert.Equal([SettingsPage.Wifi, SettingsPage.Bluetooth, SettingsPage.Sound, SettingsPage.Power, SettingsPage.DateAndTime], rig.WindowsSettings.Opened);
    });

    [Theory]
    [InlineData("en-US", "January 2027", "Sun", "27")]
    [InlineData("id-ID", "Januari 2027", null, null)]
    [InlineData("de-DE", "Januar 2027", "Mo", "28")]
    public void TheCalendarFollowsTheRegion(string culture, string title, string? firstName, string? firstDay)
    {
        var calendar = new CalendarViewModel(new TrayRig.FakeClock { Culture = CultureInfo.GetCultureInfo(culture) });
        Assert.Equal((title, 42, 7), (calendar.Title, calendar.Days.Count, calendar.DayNames.Count));
        if (firstName is not null)
            Assert.Equal((firstName, firstDay), (calendar.DayNames[0], calendar.Days[0].Number));
        Assert.Equal("2", Assert.Single(calendar.Days, d => d.IsToday).Number);
        Assert.Equal(31, calendar.Days.Count(d => d.IsInMonth));
    }

    [Fact]
    public void TheCalendarGoesToOtherMonthsAndBackToToday() => RunOnSta(() =>
    {
        using var rig = Ready();
        rig.Model.ClockCommand.Execute(null);
        DockRig.Pump();
        var calendar = rig.Model.Calendar;
        calendar.PreviousCommand.Execute(null);
        Assert.Equal(("December 2026", true), (calendar.Title, calendar.IsElsewhere));
        Assert.DoesNotContain(calendar.Days, d => d.IsToday && d.IsInMonth);
        calendar.NextCommand.Execute(null);
        calendar.NextCommand.Execute(null);
        Assert.Equal(("February 2027", 28), (calendar.Title, calendar.Days.Count(d => d.IsInMonth)));
        calendar.TodayCommand.Execute(null);
        Assert.Equal(("January 2027", false), (calendar.Title, calendar.IsElsewhere));
        DockRig.Pump();
        Assert.Contains(In<TextBlock>(rig.Flyout), t => AutomationProperties.GetName(t).StartsWith("Today, Saturday", StringComparison.Ordinal));

        calendar.NextCommand.Execute(null);
        rig.Clock.LocalNow = rig.Clock.LocalNow.AddHours(15); // midnight
        rig.Minute.Fire();
        Assert.Equal("3", Assert.Single(calendar.Days, d => d.IsToday).Number);
    });

    [Fact]
    public void TheCalendarStopsWhereDatesEnd()
    {
        var calendar = new CalendarViewModel(new TrayRig.FakeClock { LocalNow = new DateTimeOffset(9997, 12, 5, 0, 0, 0, TimeSpan.Zero) });
        calendar.NextCommand.Execute(null);
        Assert.Equal("December 9997", calendar.Title);
    }
}
