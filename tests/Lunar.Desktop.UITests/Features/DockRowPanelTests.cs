using System.Diagnostics;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Lunar.Application.Settings.Models;
using Lunar.Desktop.Features.Dock;
using Xunit;
using static Lunar.Desktop.UITests.Shell.IslandLookTests;

namespace Lunar.Desktop.UITests.Features;

/// <summary>FE-75: icons grow near the pointer, slide, can be dragged, and keep their order.</summary>
public sealed class DockRowPanelTests
{
    private static LunarSettings Pinned(params string[] keys) => LunarSettings.Defaults with { Dock = new DockSettings { Pins = string.Join('|', keys) } };

    private static DockRig Started(bool moving = true, params string[] keys)
    {
        var rig = new DockRig(settings: Pinned(keys.Length == 0 ? ["a", "b", "c", "d"] : keys));
        rig.Start();
        rig.Settle();
        rig.Window.SetMotion(magnifies: true, still: !moving);
        Rest(rig);
        return rig;
    }

    private static void Rest(DockRig rig)
    {
        DockRig.Pump();
        DockRig.Until(() => !rig.Window.Icons!.IsMoving);
        DockRig.Pump();
    }

    private static double Scale(DockRig rig, int place)
    {
        var button = rig.Window.ButtonOf(rig.Model.Places[place])!;
        var part = (Grid)button.Template.FindName("Grower", button);
        return part.RenderTransform is ScaleTransform scale ? scale.ScaleX : 1;
    }

    private static double Middle(DockRig rig, int place)
    {
        var button = rig.Window.ButtonOf(rig.Model.Places[place])!;
        return button.TranslatePoint(new Point(button.ActualWidth / 2, 0), rig.Window).X - (rig.Window.ActualWidth / 2);
    }

    [Fact]
    public void IconsGrowNearThePointerAndTheWindowStays() => RunOnSta(() =>
    {
        using var rig = Started();
        var (left, width, pane) = (rig.Window.Left, rig.Window.ActualWidth, rig.Window.Glass.ActualWidth);
        rig.Window.Icons!.Point(0); // five places: the third is in the middle
        Rest(rig);
        Assert.Equal(1 + DockRowPanel.Grow, Scale(rig, 2), 2);
        Assert.Equal(Scale(rig, 1), Scale(rig, 3), 3);
        Assert.InRange(Scale(rig, 1), 1.1, Scale(rig, 2) - 0.05);
        Assert.Equal(0, Middle(rig, 2), 1.0);
        Assert.Equal((left, width), (rig.Window.Left, rig.Window.ActualWidth));
        Assert.InRange(rig.Window.Glass.ActualWidth - pane, 20, 2 * DockLayout.Room);

        // No icon covers another.
        for (var i = 1; i < 5; i++)
            Assert.True(Middle(rig, i) - Middle(rig, i - 1) >= (DockLayout.IconSize * (Scale(rig, i) + Scale(rig, i - 1)) / 2) + 4);

        rig.Window.Icons.Point(null);
        Rest(rig);
        Assert.Equal(1, Scale(rig, 2), 3);
        Assert.Equal(pane, rig.Window.Glass.ActualWidth, 1.0);
    });

    [Fact]
    public void WithReducedMotionOrItsSwitchNothingGrowsAndNoFrameIsDrawn() => RunOnSta(() =>
    {
        using var rig = Started(moving: false);
        rig.Window.Icons!.Point(0);
        DockRig.Pump();
        Assert.False(rig.Window.Icons.IsMoving);
        Assert.Equal(1, Scale(rig, 2));

        rig.Window.SetMotion(magnifies: false, still: false);
        rig.Window.Icons.Point(0);
        Rest(rig);
        Assert.Equal(1, Scale(rig, 2));

        rig.Change(s => s with { Dock = s.Dock with { Magnify = false }, Appearance = s.Appearance with { ReduceMotion = true } });
        Assert.Equal((false, true), (rig.Window.Icons.Magnifies, rig.Window.Icons.IsStill));
    });

    [Fact]
    public void ADraggedAppTakesItsPlaceAndKeepsIt() => RunOnSta(() =>
    {
        using var rig = Started();
        var app = rig.App("a");
        rig.Window.Drag(app, Middle(rig, 3)); // over c
        DockRig.Pump();
        Assert.Equal("< b c a d", rig.Row);
        Assert.Equal("a|b|c|d", rig.Settings.Current.Dock.Pins); // not before it is let go
        rig.Model.Drop();
        rig.Window.Icons!.Hold(null);
        DockRig.Until(() => rig.Settings.Current.Dock.Pins == "b|c|a|d");
        rig.Settle();
        Rest(rig);
        Assert.Equal("< b c a d", rig.Row);
        Assert.Equal(DockRowPanel.Slot, Middle(rig, 4) - Middle(rig, 3), 1.0);

        rig.Window.Drag(app, -500);
        Assert.Equal("< a b c d", rig.Row);
        rig.Model.CancelDrag();
        rig.Window.Icons.Hold(null);
        Assert.Equal("< b c a d", rig.Row);
        Rest(rig);
    });

    [Fact]
    public void AnOpenAppDraggedAmongThePinnedOnesIsPinned() => RunOnSta(() =>
    {
        using var rig = Started(true, "a", "b");
        rig.Open(new Lunar.Application.Dock.AppWindow(1, "x", "", false, false), new Lunar.Application.Dock.AppWindow(2, "y", "", false, false));
        Rest(rig);
        rig.Window.Drag(rig.App("y"), Middle(rig, 4));
        Assert.Equal("< a b x y", rig.Row);
        rig.Window.Drag(rig.App("y"), Middle(rig, 1));
        Assert.Equal("< y a b x", rig.Row);
        rig.Model.Drop();
        DockRig.Until(() => rig.Settings.Current.Dock.Pins == "y|a|b");
    });

    [Fact]
    public void TheOrderCanBeChangedWithoutAMouse() => RunOnSta(() =>
    {
        using var rig = Started();
        Assert.False(rig.Model.CanMoveBy(rig.App("a"), -1));
        DockAppsViewTests.Choose(rig, "a", "Move to the right");
        DockRig.Until(() => rig.Settings.Current.Dock.Pins == "b|a|c|d");
        rig.Settle();
        DockRig.Until(() => rig.Row == "< b a c d");
        DockAppsViewTests.Choose(rig, "d", "Move to the left");
        DockRig.Until(() => rig.Settings.Current.Dock.Pins == "b|a|d|c");
    });

    [Fact]
    public void ANewAppComesInAndTheOthersMakeRoom() => RunOnSta(() =>
    {
        using var rig = Started();
        rig.Open(new Lunar.Application.Dock.AppWindow(1, "x", "", false, true));
        rig.Window.SetMotion(magnifies: true, still: false);
        Rest(rig);
        Assert.Equal(6, rig.Model.Places.Count);
        for (var i = 0; i < 6; i++)
            Assert.Equal((i - 2.5) * DockRowPanel.Slot, Middle(rig, i), 1.0);
        Assert.Equal(1, Scale(rig, 5), 3);
    });

    /// <summary>The mark of the prototype: no visible halt (50 ms), and at least 93 % of the pictures within 20 ms. LUNAR_MEASURE_DIR=&lt;folder&gt;.</summary>
    [Fact]
    public void MeasuresTheGrowingOfTheRealDock()
    {
        var folder = System.Environment.GetEnvironmentVariable("LUNAR_MEASURE_DIR");
        if (string.IsNullOrEmpty(folder))
            Assert.Skip("Draws on the real screen for some seconds; set LUNAR_MEASURE_DIR.");
        RunOnSta(() =>
        {
            using var rig = new DockRig(settings: Pinned([.. Enumerable.Range(0, 14).Select(i => "app" + i)]), realGlass: true);
            var display = new Lunar.Application.Shell.Models.DisplayInfo("real", true, new(0, 0, 1920, 1080), new(0, 0, 1920, 1020), DockRig.Dpi, DockRig.Dpi);
            rig.Displays.All = [display];
            rig.Start();
            rig.Settle();
            DockRig.Until(() => rig.Window.Glass.ShowsGlass);
            Rest(rig);
            List<double> frames = [];
            TimeSpan? last = null;
            var clock = Stopwatch.StartNew();
            void OnFrame(object? sender, EventArgs e)
            {
                var now = ((RenderingEventArgs)e).RenderingTime;
                if (now == last)
                    return;
                if (last is { } before && clock.ElapsedMilliseconds > 300)
                    frames.Add((now - before).TotalMilliseconds);
                last = now;
                rig.Window.Icons!.Point(Math.Sin(clock.Elapsed.TotalSeconds * 1.6) * 260);
            }

            CompositionTarget.Rendering += OnFrame;
            Glass.GlassOnScreenTests.Rest(6000);
            CompositionTarget.Rendering -= OnFrame;
            var sorted = frames.Order().ToList();
            var within = 100.0 * sorted.Count(f => f <= 20) / sorted.Count;
            Directory.CreateDirectory(folder);
            File.AppendAllText(System.IO.Path.Combine(folder, "dock.txt"), string.Create(CultureInfo.InvariantCulture,
                $"15 icons, glass at {rig.Settings.Current.Dock.Transparency} %: {frames.Count / 5.7:0} frames/s, p95 {sorted[(int)(sorted.Count * 0.95)]:0.0} ms, longest {sorted[^1]:0.0} ms, within 20 ms {within:0.0} %{System.Environment.NewLine}"));
            Assert.True(within >= 93 && sorted[^1] < 50, $"within 20 ms {within:0.0} %, longest {sorted[^1]:0.0} ms");
        });
    }
}
