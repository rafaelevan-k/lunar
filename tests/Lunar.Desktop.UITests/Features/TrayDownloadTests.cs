using System.Globalization;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using Lunar.Application.Abstractions.System;
using Lunar.Application.Settings.Models;
using Lunar.Desktop.Features.Tray;
using Xunit;
using static Lunar.Desktop.UITests.Shell.IslandLookTests;

namespace Lunar.Desktop.UITests.Features;

/// <summary>FE-81 and FE-83: the button for downloads in the tray, and the two bars behind it.</summary>
public sealed class TrayDownloadTests
{
    private const long Mega = 1024 * 1024;

    private static readonly TraySettings Both = new() { BrowserDownloads = true, SteamDownloads = true };

    private static DownloadProgress Running(long done, long? total, double? speed, int count = 1, bool paused = false) => new(count, done, total, speed, paused, false);

    private static List<ProgressBar> Bars(DependencyObject root)
    {
        List<ProgressBar> found = [];
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
        {
            var child = VisualTreeHelper.GetChild(root, i);
            if (child is ProgressBar bar)
                found.Add(bar);
            found.AddRange(Bars(child));
        }

        return found;
    }

    [Fact]
    public void SwitchedOffItsWindowAndItsModelAreGoneFromMemoryToo() => RunOnSta(() => // FE-79
    {
        DockRig.WakeAccessibility();
        using var rig = new TrayRig();
        rig.Start();
        var (window, model) = Remember(rig);
        var gone = 0;
        rig.Part.Gone += () => gone++;
        rig.Change(t => t with { Enabled = false });
        Assert.Equal(1, gone);
        rig.Backdrop.Watches.Clear(); // the stand-in remembers whom it told
        Assert.True(DockRig.IsGone(window), "the window is still held");
        Assert.True(DockRig.IsGone(model), "the model is still held");

        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
        static (WeakReference, WeakReference) Remember(TrayRig rig) => (new WeakReference(rig.Window), new WeakReference(rig.Model));
    });

    [Fact]
    public void TheButtonIsThereWhileDownloadsAreFollowedAndTheBarsAreBehindIt() => RunOnSta(() =>
    {
        using var rig = new TrayRig(tray: Both);
        rig.Start();
        var width = rig.Window.Glass.ActualWidth;
        Assert.True(rig.Window.DownloadsButton.IsVisible);
        Assert.Equal("Downloads: nothing is running", AutomationProperties.GetName(rig.Window.DownloadsButton));
        rig.Downloads.Tell(new(Running(36 * Mega, 120 * Mega, 6 * Mega), null));
        DockRig.Pump();
        Assert.Equal("Downloads: 30% there", AutomationProperties.GetName(rig.Window.DownloadsButton));
        Assert.Equal(width, rig.Window.Glass.ActualWidth); // nothing in the tray moves
        Assert.Null(rig.Part.Flyout); // and nothing opens by itself

        rig.Window.DownloadsButton.Command.Execute(null);
        DockRig.Pump();
        Assert.Equal([true, false], Bars(rig.Flyout).Select(b => b.IsVisible));
        rig.Downloads.Tell(new(Running(36 * Mega, 120 * Mega, 6 * Mega), Running(Mega, 2 * Mega, null)));
        DockRig.Pump();
        Assert.Equal([30.0, 50.0], Bars(rig.Flyout).Select(b => b.Value));
        Assert.Equal(30.3, rig.Model.DownloadPercent!.Value, 0.1);
        rig.Downloads.Tell(new(null, Running(Mega, null, null)));
        Assert.Equal("Downloads: running", rig.Model.DownloadsName);
        rig.Downloads.Tell(default);
        DockRig.Pump();
        Assert.DoesNotContain(Bars(rig.Flyout), b => b.IsVisible);

        rig.Change(t => t with { BrowserDownloads = false, SteamDownloads = false });
        Assert.False(rig.Window.DownloadsButton.IsVisible);
        Assert.Null(rig.Part.Flyout);
    });

    [Theory]
    [InlineData(34_000_000L, 120_000_000L, 6_000_000.0, "en-US", "32.4 / 114 MB", "5.72 MB/s")]
    [InlineData(34_000_000L, 120_000_000L, 6_000_000.0, "id-ID", "32,4 / 114 MB", "5,72 MB/s")]
    [InlineData(5_300_000_000L, 48_000_000_000L, 125_000_000.0, "en-US", "4.94 / 44.7 GB", "119 MB/s")]
    [InlineData(12_000_000L, 48_000_000_000L, null, "en-US", "11.4 MB / 44.7 GB", "–")]
    [InlineData(34_000_000L, null, 50_000.0, "en-US", "32.4 MB", "0.05 MB/s")]
    public void SizesAreInMegabytesAndSoIsTheSpeed(long done, long? total, double? speed, string culture, string amount, string told)
    {
        var bar = new TrayDownload("Steam");
        bar.Show(Running(done, total, speed), CultureInfo.GetCultureInfo(culture));
        Assert.Equal((amount, told, total is null), (bar.Amount, bar.Speed, bar.IsUnknown));
    }

    [Fact]
    public void SeveralAreCountedAndEverythingIsSaidInWords() => RunOnSta(() =>
    {
        using var rig = new TrayRig(tray: Both);
        rig.Start();
        rig.Downloads.Tell(new(Running(36 * Mega, 120 * Mega, 6 * Mega, count: 3), Running(36 * Mega, null, 6 * Mega)));
        rig.Model.DownloadsCommand.Execute(null);
        DockRig.Pump();
        Assert.Equal(["Browser · 3 files: 36.0 MB of 120 MB downloaded, 6.00 megabytes per second", "Steam: 36.0 MB downloaded, total size not known, 6.00 megabytes per second"],
            Bars(rig.Flyout).Select(AutomationProperties.GetName));
        rig.Downloads.Tell(new(Running(36 * Mega, 120 * Mega, 0, paused: true), null));
        Assert.Equal("Paused", rig.Model.Downloads[0].Speed);
        Assert.EndsWith("Paused", rig.Model.Downloads[0].AccessibleName, StringComparison.Ordinal);
    });

    [Fact]
    public void AnUnknownSizeMovesUnlessNothingMayMove() => RunOnSta(() =>
    {
        using var rig = new TrayRig(tray: Both);
        rig.Start();
        rig.Model.SetStill(false);
        rig.Downloads.Tell(new(Running(36 * Mega, null, 6 * Mega), null));
        rig.Model.DownloadsCommand.Execute(null);
        DockRig.Pump();
        var bar = Bars(rig.Flyout)[0];
        Assert.True(bar.IsIndeterminate);
        var runner = (Border)bar.Template.FindName("Runner", bar);
        var moving = (TranslateTransform)runner.RenderTransform;
        DockRig.Until(() => moving.X > 20);

        rig.Model.SetStill(true);
        DockRig.Pump();
        Assert.Equal(0, moving.X);
        Assert.Equal(bar.ActualWidth, runner.ActualWidth, 1.0); // no part of it looks like a percentage
    });

    [Fact]
    public void OnlyWhatIsTurnedOnAndSeenIsFollowed() => RunOnSta(() =>
    {
        using var rig = new TrayRig();
        rig.Start();
        Assert.Null(rig.Downloads.Followed); // off until it is turned on
        rig.Change(t => t with { SteamDownloads = true });
        Assert.Equal((false, true), rig.Downloads.Followed);
        rig.Change(t => t with { BrowserDownloads = true });
        Assert.Equal((true, true), rig.Downloads.Followed);
        rig.Downloads.Tell(new(Running(1, 2, 3), Running(1, 2, 3)));
        rig.Change(t => t with { BrowserDownloads = false });
        Assert.Equal([false, true], rig.Model.Downloads.Select(d => d.IsShown));

        rig.Fullscreen.Fill(DockRig.Main);
        DockRig.Pump();
        Assert.Null(rig.Downloads.Followed);
        rig.Fullscreen.Fill(null);
        DockRig.Pump();
        Assert.Equal((false, true), rig.Downloads.Followed);
        rig.Change(t => t with { SteamDownloads = false });
        Assert.DoesNotContain(rig.Model.Downloads, d => d.IsShown);
        Assert.False(rig.Downloads.Runs);
        rig.Change(t => t with { SteamDownloads = true });
        rig.Change(t => t with { Enabled = false });
        Assert.False(rig.Downloads.Runs);
    });
}
