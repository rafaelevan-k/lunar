using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Media;
using Lunar.Application.Abstractions.System;
using Lunar.Application.Settings.Models;
using Lunar.Desktop.Features.Tray;
using Xunit;
using static Lunar.Desktop.UITests.Shell.IslandLookTests;

namespace Lunar.Desktop.UITests.Features;

/// <summary>FE-73: the rings for memory, processor and graphics card.</summary>
public sealed class TrayLoadTests
{
    private static List<LoadRing> Rings(DependencyObject root)
    {
        List<LoadRing> found = [];
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
        {
            var child = VisualTreeHelper.GetChild(root, i);
            if (child is LoadRing ring)
                found.Add(ring);
            found.AddRange(Rings(child));
        }

        return found;
    }

    [Fact]
    public void EachRingHasItsNameAndNumberAndAMissingValueIsADash() => RunOnSta(() =>
    {
        using var rig = new TrayRig();
        rig.Start();
        Assert.Equal(["RAM –", "CPU –", "GPU –"], rig.Model.Loads.Select(l => $"{l.Name} {l.Text}"));
        rig.Load.Tell(new PcLoad(78.6, 4.4, null));
        DockRig.Pump();
        Assert.Equal(["RAM 79%", "CPU 4%", "GPU –"], rig.Model.Loads.Select(l => $"{l.Name} {l.Text}"));
        var rings = Rings(rig.Window);
        Assert.Equal(["Memory: 79% in use", "Processor: 4% in use", "Graphics card: not available"], rings.Select(AutomationProperties.GetName));
        Assert.All(rings, ring => Assert.True(UIElementAutomationPeer.CreatePeerForElement(ring).IsControlElement()));
    });

    [Fact]
    public void AlmostFullIsSaidByAColourToo() => RunOnSta(() =>
    {
        using var rig = new TrayRig();
        rig.Start();
        rig.Load.Tell(new PcLoad(95, 89, 100));
        DockRig.Pump();
        Assert.Equal([true, false, true], rig.Model.Loads.Select(l => l.IsHigh));
    });

    [Fact]
    public void WithReducedMotionTheRingIsThereAtOnce() => RunOnSta(() =>
    {
        using var rig = new TrayRig();
        rig.Start();
        var saved = rig.Settings.UpdateAsync(s => s with { Appearance = s.Appearance with { ReduceMotion = true } }, CancellationToken.None);
        DockRig.Until(() => saved.IsCompleted);
        DockRig.Pump();
        rig.Load.Tell(new PcLoad(20, 20, 20));
        rig.Load.Tell(new PcLoad(70, 20, 20));
        Assert.Equal(70, Rings(rig.Window)[0].Shown);
    });

    [Fact]
    public void TheRingGoesToANewValueAndStops() => RunOnSta(() =>
    {
        using var rig = new TrayRig();
        rig.Start();
        rig.Model.SetStill(false);
        rig.Load.Tell(new PcLoad(20, 20, 20));
        var ring = Rings(rig.Window)[0];
        Assert.Equal(20, ring.Shown); // the first value is not a movement
        rig.Load.Tell(new PcLoad(70, 20, 20));
        Assert.True(ring.Shown < 70);
        DockRig.Until(() => ring.Shown == 70);
    });

    [Fact]
    public void ReadOnlyWhileTheRingsCanBeSeen() => RunOnSta(() =>
    {
        using var rig = new TrayRig(tray: new TraySettings { Usage = false });
        rig.Start();
        Assert.False(rig.Load.Runs);
        Assert.Equal(Visibility.Collapsed, rig.Window.Loads.Visibility);
        var width = rig.Window.Glass.ActualWidth;

        rig.Change(t => t with { Usage = true });
        Assert.True(rig.Load.Runs);
        Assert.True(rig.Window.Glass.ActualWidth > width + 100);

        var peers = Rings(rig.Window).Select(UIElementAutomationPeer.CreatePeerForElement).ToList();
        Assert.All(peers, peer => Assert.True(peer.IsControlElement()));
        rig.Change(t => t with { Usage = false });
        Assert.False(rig.Load.Runs);
        Assert.Equal(width, rig.Window.Glass.ActualWidth);
        Assert.All(peers, peer => Assert.False(peer.IsControlElement())); // a screen reader does not find them either
        rig.Change(t => t with { Usage = true });

        rig.Fullscreen.Fill(DockRig.Main);
        DockRig.Pump();
        Assert.False(rig.Load.Runs);
        rig.Fullscreen.Fill(null);
        DockRig.Pump();
        Assert.True(rig.Load.Runs);

        rig.Change(t => t with { Enabled = false });
        Assert.False(rig.Load.Runs);
    });
}
