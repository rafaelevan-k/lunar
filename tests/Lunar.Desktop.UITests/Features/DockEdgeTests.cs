using System.Windows.Media;
using Lunar.Application.Settings.Models;
using Lunar.Application.Shell.Models;
using Lunar.Desktop.Features.Dock;
using Lunar.Desktop.Glass;
using Xunit;
using static Lunar.Desktop.UITests.Shell.IslandLookTests;

namespace Lunar.Desktop.UITests.Features;

/// <summary>ADR-0051: the dock steps away for a maximized window, comes back at the lower edge, and never shows over an app that fills the display.</summary>
public sealed class DockEdgeTests
{
    private static readonly PixelPoint AtEdge = new(-20000 + 300, 1079);
    private static readonly PixelPoint InDock = new(-20000 + 960, 1050);
    private static readonly PixelPoint Above = new(-20000 + 960, 600);

    [Fact]
    public void ItStepsAwayForAMaximizedWindowAndComesBackWhenItIsGone() => RunOnSta(() =>
    {
        using var rig = Started();
        var changes = 0;
        rig.Part.EdgeChanged += () => changes++;
        rig.Fullscreen.Take("another display");
        Assert.True(rig.Window.IsUp);

        rig.Fullscreen.Take(DockRig.Main);
        Assert.False(rig.Window.IsUp);
        Assert.True(rig.Part.IsAway);
        DockRig.Until(() => !rig.Window.IsVisible); // it slides
        Assert.Null(rig.Backdrop.Watches[0].Area); // and then nothing is read
        Assert.Null(rig.EdgeTimer.Pending); // nor is the pointer looked at

        rig.Fullscreen.Take(null);
        Assert.True(rig.Window.IsVisible);
        Assert.Null(rig.Part.Edge!.Edge);
        Assert.Equal(2, changes);
        DockRig.Until(() => Down(rig) == 0);
    });

    [Fact]
    public void ThePointerBringsItBackWhenItRestsAtTheEdgeAndItGoesAfterThePointerLeft() => RunOnSta(() =>
    {
        using var rig = Away();
        var edge = rig.Part.Edge!.Edge!;
        Assert.Equal((-20000d, 1078d, 2d), (Pixels(edge.Left), Pixels(edge.Top), Pixels(edge.Height)));
        // Windows makes no window much wider than all real displays together, and the one here is made up.
        Assert.InRange(Pixels(edge.Width), Math.Min(1920, System.Windows.Forms.SystemInformation.VirtualScreen.Width), 1920);
        Assert.True(Lunar.Desktop.Shell.NonActivatingWindowStyle.IsApplied(new System.Windows.Interop.WindowInteropHelper(edge).Handle));

        // It only passed by.
        rig.Pointer = Above;
        Enter(edge);
        Assert.Equal(LowerEdge.Rest, rig.EdgeTimer.Pending);
        rig.EdgeTimer.Fire();
        Assert.False(rig.Window.IsUp);

        rig.Pointer = AtEdge;
        Enter(edge);
        rig.EdgeTimer.Fire();
        Assert.True(rig.Window.IsUp && rig.Window.IsVisible);
        Assert.Null(rig.Part.Edge!.Edge); // what is under the pointer is the dock's now

        rig.Pointer = InDock;
        Look(rig, 20);
        Assert.True(rig.Window.IsUp);

        rig.Pointer = Above;
        Look(rig, LowerEdge.Elsewhere - 1);
        rig.Pointer = InDock; // it was only a slip
        Look(rig, 1);
        rig.Pointer = Above;
        Look(rig, LowerEdge.Elsewhere - 1);
        Assert.True(rig.Window.IsUp);
        Look(rig, 1);
        Assert.False(rig.Window.IsUp);
        DockRig.Until(() => !rig.Window.IsVisible);
        Assert.NotNull(rig.Part.Edge!.Edge);
        Assert.Null(rig.EdgeTimer.Pending);
    });

    [Fact]
    public void WhenAClickInTheDockBroughtTheWindowItStaysUntilThePointerLeaves() => RunOnSta(() =>
    {
        using var rig = Started();
        rig.Pointer = InDock;
        rig.Fullscreen.Take(DockRig.Main);
        Assert.True(rig.Window.IsUp);
        rig.Pointer = Above;
        Look(rig, LowerEdge.Elsewhere);
        Assert.False(rig.Window.IsUp);
    });

    [Fact]
    public void InAGameNothingBringsIt() => RunOnSta(() =>
    {
        using var rig = Away();
        rig.Fullscreen.Fill(DockRig.Main);
        Assert.False(rig.Window.IsVisible);
        Assert.Null(rig.Part.Edge!.Edge);

        rig.Pointer = AtEdge;
        rig.Keys.Press();
        DockRig.Pump();
        Assert.False(rig.Window.IsUp);
        Assert.Null(rig.EdgeTimer.Pending);

        rig.Fullscreen.Fill(null); // the window behind it is still maximized
        Assert.False(rig.Window.IsUp);
        Assert.NotNull(rig.Part.Edge!.Edge);
    });

    [Fact]
    public void AnAppThatFillsTheDisplayTakesItAwayAtOnceAlsoWhenThePointerBroughtIt() => RunOnSta(() =>
    {
        using var rig = Away();
        rig.Part.Edge!.Call();
        Assert.True(rig.Window.IsUp);
        rig.Pointer = InDock;
        rig.Fullscreen.Fill(DockRig.Main);
        Assert.False(rig.Window.IsVisible); // without a slide over the game
        Assert.Equal(0, Down(rig));
    });

    [Fact]
    public void ItStaysWhileAPanelOfTheTrayBesideItIsOpen() => RunOnSta(() =>
    {
        using var rig = Away();
        var busy = true;
        rig.Part.IsNeighbourInUse = () => busy;
        rig.Part.Edge!.Call();
        rig.Pointer = Above;
        Look(rig, 10);
        Assert.True(rig.Window.IsUp);
        busy = false;
        Look(rig, LowerEdge.Elsewhere);
        Assert.False(rig.Window.IsUp);
    });

    [Fact]
    public void TheShortcutBringsItWithTheKeyboard() => RunOnSta(() =>
    {
        using var rig = Away();
        rig.Keys.Press();
        DockRig.Pump();
        Assert.True(rig.Window.IsUp && rig.Window.IsVisible);
        Assert.Equal(LowerEdge.Look, rig.EdgeTimer.Pending);
    });

    [Fact]
    public void WithReducedMotionItIsThereAndGoneAtOnce() => RunOnSta(() =>
    {
        using var rig = Started(LunarSettings.Defaults with { Appearance = new AppearanceSettings { ReduceMotion = true } });
        rig.Fullscreen.Take(DockRig.Main);
        Assert.False(rig.Window.IsVisible);
        rig.Part.Edge!.Call();
        Assert.True(rig.Window.IsVisible);
        Assert.Equal(0, Down(rig));
    });

    [Fact]
    public void SwitchedOnUnderAMaximizedWindowItIsNotSeenAndSwitchedOffNothingWaitsAtTheEdge() => RunOnSta(() =>
    {
        using var rig = new DockRig();
        rig.Fullscreen.Take(DockRig.Main);
        rig.Start();
        DockRig.Until(() => rig.Taskbar.IsAway);
        Assert.False(rig.Window.IsVisible);
        var edge = rig.Part.Edge!.Edge!;
        Assert.True(edge.IsVisible);

        rig.Part.Edge!.Call();
        rig.Settle();
        Assert.True(rig.Window.IsVisible);
        Assert.NotNull(rig.Window.ButtonOf(rig.Model.Places[0])); // and it has its icons

        rig.Change(s => s with { Dock = s.Dock with { Enabled = false } });
        Assert.Null(rig.Part.Edge);
        Assert.False(edge.IsVisible);
        Assert.Null(rig.EdgeTimer.Pending);
    });

    [Fact]
    public void ATurnInTheMiddleOfTheWayStartsWhereItIs() => RunOnSta(() =>
    {
        if (!System.Windows.SystemParameters.ClientAreaAnimation)
            return; // Windows shows no movement here, so there is no middle
        using var rig = Started();
        rig.Fullscreen.Take(DockRig.Main);
        DockRig.Until(() => Down(rig) > 5);
        var at = Down(rig);
        rig.Fullscreen.Take(null);
        DockRig.Until(() => Down(rig) == 0);
        Thread.Sleep(250);
        DockRig.Pump();
        Assert.True(at < 66 && rig.Window.IsVisible); // the end of the first way does not hide it
    });

    [Fact]
    public void WhatStandsAtTheLowerRightGoesWithItAndWhatIsAboveStays() => RunOnSta(() =>
    {
        var away = false;
        using var low = new TrayRig(tray: new TraySettings { Corner = TrayCorner.LowerRight, UsageCorner = TrayCorner.UpperRight }) { LowerEdgeAway = () => away };
        low.Start();
        away = true;
        low.Part.Arrange();
        Assert.False(low.Window.IsUp);
        Assert.True(low.Usage.IsUp);
        DockRig.Until(() => !low.Window.IsVisible);
        Assert.Null(low.Minute.Pending); // no clock runs for what nobody sees

        away = false;
        low.Part.Arrange();
        Assert.True(low.Window.IsVisible);
    });

    [Fact]
    public void TheMarkOfAnOpenAppIsInTheGlassBelowItsIcon() => RunOnSta(() =>
    {
        using var rig = Started();
        rig.Open(new Lunar.Application.Dock.AppWindow(1, "open", "", false, false), new Lunar.Application.Dock.AppWindow(2, "front", "", false, true));
        rig.Window.UpdateLayout();
        foreach (var (app, width) in new[] { ("open", 8.0), ("front", 20.0) })
        {
            var button = rig.Window.ButtonOf(rig.App(app))!;
            var mark = (System.Windows.FrameworkElement)button.Template.FindName("Mark", button);
            var place = mark.TransformToAncestor(rig.Window.Glass).TransformBounds(new System.Windows.Rect(mark.RenderSize));
            Assert.Equal(width, place.Width, 1.0);
            Assert.True(mark.IsVisible);
            Assert.InRange(place.Top, DockLayout.Head + DockLayout.IconSize + 1, DockLayout.PaneHeight);
            Assert.InRange(place.Bottom, 0, DockLayout.PaneHeight - 1);
        }

        var start = rig.Window.ButtonOf(rig.Model.Places[0])!;
        Assert.False(((System.Windows.UIElement)start.Template.FindName("Mark", start)).IsVisible);
    });

    // The real windows of another app, the real pointer and real screenshots; only the Windows taskbar is left alone.
    [Fact]
    public void WithARealMaximizedWindowARealPointerAndRealScreenshots()
    {
        if (string.IsNullOrEmpty(Environment.GetEnvironmentVariable("LUNAR_REAL_POINTER")))
            Assert.Skip("Takes the pointer and covers the screen for some seconds. Set LUNAR_REAL_POINTER=1 to run it.");
        RunOnSta(() =>
        {
            using var rig = new DockRig(on: false);
            using var displays = new Lunar.Windows.Environment.MonitorInfoProvider();
            using var watch = new Lunar.Windows.Display.WindowsFullscreenMonitor();
            using var guard = new Lunar.Desktop.Shell.CaptureExclusionGuard(new Lunar.Windows.Shell.WindowsCaptureExclusion());
            guard.StartWatching();
            using var settings = new Lunar.Application.Settings.SettingsService(new SettingsWindowTests.Repository { Stored = LunarSettings.Defaults with { Dock = LunarSettings.Defaults.Dock with { Enabled = true } } });
            settings.LoadAsync(CancellationToken.None).GetAwaiter().GetResult();
            var ui = System.Windows.Threading.Dispatcher.CurrentDispatcher;
            using var part = new DockPart(settings, displays, watch, rig.Taskbar, new Lunar.Windows.Capture.ScreenBackdrop(), rig.Glass,
                () => new DockViewModel(settings, rig.Apps, rig.Apps, rig.Panels, work => ui.BeginInvoke(work)), _ => Task.CompletedTask, guard, work => ui.BeginInvoke(work));
            var display = displays.GetDisplays().Value.Single(d => d.IsPrimary).Bounds;
            var before = System.Windows.Forms.Cursor.Position;
            using var app = Script("$f.WindowState = 'Maximized'", "$f.WindowState = 'Normal'; $f.FormBorderStyle = 'None'; $f.Bounds = [Windows.Forms.Screen]::PrimaryScreen.Bounds",
                "$f.FormBorderStyle = 'Sizable'; $f.WindowState = 'Maximized'",
                "$f.WindowState = 'Normal'; $f.SetBounds(200, 200, 500, 300)");
            try
            {
                var middle = new System.Drawing.Point(display.X + (display.Width / 2), display.Y + (display.Height / 2));
                System.Windows.Forms.Cursor.Position = middle;
                part.Start();
                DockRig.Until(() => part.Window is { } window && window.DataContext is DockViewModel);

                Step(app, "1");
                Wait(1000);
                Assert.False(part.Window!.IsVisible, "a maximized window is open");
                var without = Shot(display); // this may not be the only thing at the edge, so only what changes counts

                Edge(display);
                Wait(900);
                Assert.True(part.Window!.IsVisible, "the pointer rests at the edge");
                Assert.InRange(Same(without, Shot(display)), 0, 0.9); // the dock is in a screenshot
                System.Windows.Forms.Cursor.Position = middle;
                Wait(1100);
                Assert.False(part.Window!.IsVisible, "the pointer has left");
                Assert.InRange(Same(without, Shot(display)), 0.99, 1);

                Step(app, "2");
                Wait(500);
                Edge(display);
                Wait(900);
                Assert.False(part.Window!.IsVisible, "an app fills the display");
                Assert.InRange(Shot(display).Count(pixel => (pixel & 0xFFFFFF) == 0x0000FF) / 18000.0, 0.99, 1); // nothing but the app
                System.Windows.Forms.Cursor.Position = middle;

                Step(app, "3");
                Wait(600);
                Edge(display);
                Wait(900);
                Assert.True(part.Window!.IsVisible, "maximized again");
                System.Windows.Forms.Cursor.Position = middle;
                Wait(1100);
                Assert.False(part.Window!.IsVisible);
                var away = Use(15);
                Step(app, "4");
                Wait(1000);
                var others = watch.IsLowerEdgeTaken(displays.GetDisplays().Value.Single(d => d.IsPrimary).Id).Value;
                if (others) // somebody else's window is maximized on this PC: only the pointer keeps the dock there, which costs a little more
                {
                    Edge(display);
                    Wait(900);
                }

                Assert.True(part.Window!.IsVisible, "an ordinary window is open");
                var there = Use(15);
                TestContext.Current.TestOutputHelper?.WriteLine($"at rest, of the whole processor: away {away:P3}, there {there:P3}{(others ? ", under the pointer" : "")}");
                Assert.InRange(away, 0, 0.01);
                Assert.InRange(there, 0, 0.01);
            }
            finally
            {
                System.Windows.Forms.Cursor.Position = before;
                if (!app.HasExited)
                    app.Kill();
                app.WaitForExit();
            }
        });

        static void Edge(PixelRect display) => System.Windows.Forms.Cursor.Position = new System.Drawing.Point(display.X + (display.Width / 2) + 40, display.Bottom - 1);

        static void Wait(int milliseconds)
        {
            var end = Environment.TickCount64 + milliseconds;
            while (Environment.TickCount64 < end)
            {
                DockRig.Pump();
                Thread.Sleep(5);
            }
        }

        // As the app does it: the thread sleeps until there is something to do.
        static double Use(int seconds)
        {
            using var process = System.Diagnostics.Process.GetCurrentProcess();
            var before = process.TotalProcessorTime;
            var frame = new System.Windows.Threading.DispatcherFrame();
            var end = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromSeconds(seconds) };
            end.Tick += (_, _) => frame.Continue = false;
            end.Start();
            System.Windows.Threading.Dispatcher.PushFrame(frame);
            end.Stop();
            process.Refresh();
            return (process.TotalProcessorTime - before).TotalSeconds / seconds / Environment.ProcessorCount;
        }

        static void Step(System.Diagnostics.Process app, string step)
        {
            app.StandardInput.WriteLine(step);
            Assert.Equal(step, app.StandardOutput.ReadLine());
        }

        static double Same(int[] one, int[] other) => one.Zip(other).Count(pair => pair.First == pair.Second) / (double)one.Length;

        // The place of the dock. It stays in memory.
        static int[] Shot(PixelRect display)
        {
            using var bitmap = new System.Drawing.Bitmap(300, 60);
            using (var graphics = System.Drawing.Graphics.FromImage(bitmap))
                graphics.CopyFromScreen(display.X + (display.Width / 2) - 150, display.Bottom - 80, 0, 0, bitmap.Size);
            return [.. Enumerable.Range(0, 300 * 60).Select(i => bitmap.GetPixel(i % 300, i / 300).ToArgb())];
        }

        static System.Diagnostics.Process Script(params string[] steps)
        {
            var script = "Add-Type -AssemblyName System.Windows.Forms; Add-Type -Name D -Namespace N -MemberDefinition '[DllImport(\"user32.dll\")] public static extern bool SetProcessDPIAware();'; [void][N.D]::SetProcessDPIAware(); "
                + "$f = New-Object Windows.Forms.Form; $f.ShowInTaskbar = $false; $f.BackColor = [Drawing.Color]::FromArgb(0,0,255); $f.SetBounds(200, 200, 500, 300); $f.Show(); "
                + "while ($true) { $r = [Console]::In.ReadLineAsync(); while (-not $r.IsCompleted) { [Windows.Forms.Application]::DoEvents(); Start-Sleep -Milliseconds 10 }; if ($null -eq $r.Result) { break }; switch ($r.Result) { "
                + string.Concat(steps.Select((step, i) => "'" + (i + 1) + "' { " + step + " } ")) + "}; $f.Activate(); [Windows.Forms.Application]::DoEvents(); [Console]::WriteLine($r.Result) }";
            return System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("powershell.exe")
            {
                ArgumentList = { "-NoProfile", "-STA", "-Command", script },
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardInput = true,
                RedirectStandardOutput = true
            })!;
        }
    }

    private static DockRig Started(LunarSettings? settings = null)
    {
        var rig = new DockRig(settings: settings);
        rig.Start();
        DockRig.Until(() => rig.Taskbar.IsAway);
        rig.Settle();
        return rig;
    }

    private static DockRig Away()
    {
        var rig = Started();
        rig.Fullscreen.Take(DockRig.Main);
        DockRig.Until(() => !rig.Window.IsVisible);
        return rig;
    }

    private static void Look(DockRig rig, int times)
    {
        for (var i = 0; i < times; i++)
        {
            Assert.Equal(LowerEdge.Look, rig.EdgeTimer.Pending);
            rig.EdgeTimer.Fire();
        }
    }

    private static void Enter(System.Windows.Window edge) =>
        edge.RaiseEvent(new System.Windows.Input.MouseEventArgs(System.Windows.Input.Mouse.PrimaryDevice, 0) { RoutedEvent = System.Windows.Input.Mouse.MouseEnterEvent });

    // How far the glass has slid down.
    private static double Down(DockRig rig) => (((System.Windows.UIElement)rig.Window.Content).RenderTransform as TranslateTransform)?.Y ?? 0;

    private static double Pixels(double units) => Math.Round(units * DockRig.Dpi / 96.0);
}
