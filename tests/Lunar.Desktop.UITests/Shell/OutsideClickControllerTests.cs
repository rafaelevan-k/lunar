using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Threading;
using Lunar.Application.Abstractions.Shell;
using Lunar.Application.Notes;
using Lunar.Application.Settings;
using Lunar.Application.Settings.Models;
using Lunar.Application.Shell;
using Lunar.Application.Shell.Models;
using Lunar.Application.Shell.UseCases;
using Lunar.Desktop.Features.Notes;
using Lunar.Desktop.Features.Recorder;
using Lunar.Desktop.Shell;
using Lunar.Desktop.UITests.Features;
using Lunar.Domain.Shared;
using Lunar.Windows.Shell;
using Xunit;

namespace Lunar.Desktop.UITests.Shell;

/// <summary>
/// FE-43, ADR-0030: the open island closes on a click somewhere else. A real island window with the click watcher, the clock and the timer
/// replaced. The last test presses real buttons, so it runs only when LUNAR_REAL_POINTER is set.
/// </summary>
public sealed class OutsideClickControllerTests
{
    private static readonly TimeSpan Delay = TimeSpan.FromMilliseconds(300);

    private sealed class FakeWatcher : IPointerClickWatcher
    {
        public event Action<PointerClick>? Clicked;

        public bool Running { get; private set; }

        public bool Refuse { get; set; }

        public int Starts { get; private set; }

        public int Listeners => Clicked?.GetInvocationList().Length ?? 0;

        public Result Start()
        {
            Starts++;
            if (Refuse)
                return Result.Failure(new OperationError(ErrorCode.IoFailure, "No."));
            Running = true;
            return Result.Success();
        }

        public void Stop() => Running = false;

        public void Dispose() => Stop();

        public void Click(PixelPoint press, PixelPoint? release = null, bool own = false) =>
            Clicked?.Invoke(new PointerClick(press, release ?? press, own, 4, 4));
    }

    private sealed class Rig : IDisposable
    {
        public Rig(bool autoCollapse = true, bool show = true)
        {
            Repository.Stored = LunarSettings.Defaults with { Appearance = LunarSettings.Defaults.Appearance with { AutoCollapse = autoCollapse } };
            Settings = new SettingsService(Repository);
            Settings.LoadAsync(CancellationToken.None).GetAwaiter().GetResult();
            Machine = new TransitionIsland(Clock);
            Island = new IslandViewModel(Machine);
            Guards = new IslandGuardSet(Island.SetGuards);
            Window = new IslandWindow { DataContext = Island, Left = 300, Top = 40, Width = 380, Height = 320, ViewContent = new TextBox() };
            if (show)
                Window.Show();
            Controller = new OutsideClickController(Window, Island, Watcher, Settings, Guards, Timer, work => work());
        }

        public DuplicateDisplayHiderTests.Repository Repository { get; } = new();

        public SettingsService Settings { get; }

        public PomodoroPageTests.MovableClock Clock { get; } = new();

        public ManualTimer Timer { get; } = new();

        public FakeWatcher Watcher { get; } = new();

        public TransitionIsland Machine { get; }

        public IslandViewModel Island { get; }

        public IslandGuardSet Guards { get; }

        public IslandWindow Window { get; }

        public OutsideClickController Controller { get; }

        public PixelPoint Outside => new(Window.Outline()!.Right + 200, Window.Outline()!.Bottom + 200);

        public PixelPoint Inside => new(Window.Outline()!.X + 50, Window.Outline()!.Y + 50);

        public void Open()
        {
            Assert.True(Island.Toggle());
            Assert.True(Island.CompleteExpansion());
        }

        public void PassTheDelay()
        {
            Clock.LocalNow += Delay;
            Timer.Fire();
        }

        public void SetAutoCollapse(bool on) => Assert.True(Settings.UpdateAsync(
            s => s with { Appearance = s.Appearance with { AutoCollapse = on } }, CancellationToken.None).GetAwaiter().GetResult().IsSuccess);

        public void Dispose()
        {
            Controller.Dispose();
            Window.Close();
        }
    }

    // ---- closing ----------------------------------------------------------------------------------------------

    [Fact]
    public void AClickElsewhereClosesTheIslandAfterTheDelay() => RunOnSta(() =>
    {
        using var rig = new Rig();
        rig.Open();

        rig.Watcher.Click(rig.Outside);
        Assert.Equal(IslandVisualState.Expanded, rig.Island.State);
        Assert.Equal(Delay, rig.Timer.Delay);

        rig.PassTheDelay();
        Assert.Equal(IslandVisualState.Collapsing, rig.Island.State);
        Assert.False(rig.Watcher.Running); // stopped at the first step of closing
    });

    [Fact]
    public void ABusyIslandClosesToo() => RunOnSta(() =>
    {
        using var rig = new Rig();
        rig.Island.SetBusy(true);
        rig.Open();
        Assert.Equal(IslandVisualState.Busy, rig.Island.State);

        rig.Watcher.Click(rig.Outside);
        rig.PassTheDelay();

        Assert.Equal(IslandVisualState.Collapsing, rig.Island.State);
        Assert.True(rig.Island.IsBusy);
    });

    [Fact]
    public void PressingBackInsideCancelsIt() => RunOnSta(() =>
    {
        using var rig = new Rig();
        rig.Open();
        rig.Watcher.Click(rig.Outside);

        rig.Window.RaiseEvent(new MouseButtonEventArgs(Mouse.PrimaryDevice, 0, MouseButton.Left) { RoutedEvent = Mouse.PreviewMouseDownEvent });

        Assert.Null(rig.Timer.Pending);
        Assert.False(rig.Island.IsAutoCollapsePending);
        Assert.Equal(IslandVisualState.Expanded, rig.Island.State);
    });

    [Fact]
    public void ATimerThatFiresEarlyIsTriedAgainAndNeverForever() => RunOnSta(() =>
    {
        using var rig = new Rig();
        rig.Open();
        rig.Watcher.Click(rig.Outside);
        rig.Clock.LocalNow += Delay - TimeSpan.FromMilliseconds(5);
        rig.Timer.Fire();
        Assert.Equal(IslandVisualState.Expanded, rig.Island.State);
        rig.Clock.LocalNow += TimeSpan.FromMilliseconds(20);
        rig.Timer.Fire();
        Assert.Equal(IslandVisualState.Collapsing, rig.Island.State);

        using var setBack = new Rig();
        setBack.Open();
        setBack.Watcher.Click(setBack.Outside);
        setBack.Clock.LocalNow -= TimeSpan.FromHours(1);
        var fired = 0;
        for (; setBack.Timer.Pending is not null && fired < 100; fired++)
            setBack.Timer.Fire();
        Assert.InRange(fired, 1, 10);
        Assert.False(setBack.Island.IsAutoCollapsePending);
    });

    // ---- not closing ------------------------------------------------------------------------------------------

    [Fact]
    public void AClickInsideADragAndAClickOnALunarWindowDoNotCloseIt() => RunOnSta(() =>
    {
        using var rig = new Rig();
        rig.Open();

        rig.Watcher.Click(rig.Inside);
        rig.Watcher.Click(rig.Outside, rig.Inside); // a file dragged from Explorer to the Converter
        rig.Watcher.Click(rig.Outside, new PixelPoint(rig.Outside.X + 90, rig.Outside.Y));
        rig.Watcher.Click(rig.Outside, own: true);

        Assert.Null(rig.Timer.Pending);
        Assert.Equal(IslandVisualState.Expanded, rig.Island.State);
    });

    [Theory]
    [InlineData(nameof(IslandGuards.DialogOpen))] // the Converter's or the Records folder picker
    [InlineData(nameof(IslandGuards.DragActive))]
    [InlineData(nameof(IslandGuards.ConfirmationPending))] // a waiting overwrite question
    [InlineData(nameof(IslandGuards.FocusInside))] // the on-screen keyboard was clicked: it takes no focus
    public void AGuardHeldWhenTheDelayEndsKeepsItOpen(string guard) => RunOnSta(() =>
    {
        using var rig = new Rig();
        rig.Open();
        rig.Watcher.Click(rig.Outside);
        var guards = new IslandGuards();
        typeof(IslandGuards).GetProperty(guard)!.SetValue(guards, true);
        using var source = rig.Guards.AddSource();
        source.Set(guards);

        rig.PassTheDelay();

        Assert.Equal(IslandVisualState.Expanded, rig.Island.State);
        Assert.Null(rig.Timer.Pending); // dropped, not retried
        Assert.True(rig.Watcher.Running); // the next click counts again
    });

    [Fact]
    public void TheRecordsFolderPickerGuardsTheIslandAndTheConverterCannotClearIt() => RunOnSta(() =>
    {
        using var rig = new Rig();
        using var records = new RecordsPageTests.Rig();
        using var link = new RecordsGuardLink(rig.Guards, records.Model);
        using var converter = rig.Guards.AddSource();
        bool? whileOpen = null;
        records.Folders.WhileOpen = () =>
        {
            converter.Set(new IslandGuards { DragActive = true });
            converter.Set(IslandGuards.None);
            whileOpen = rig.Machine.Guards.DialogOpen;
        };

        records.Model.ChangeFolderCommand.Execute(null);

        Assert.True(whileOpen);
        Assert.False(rig.Machine.Guards.DialogOpen);
    });

    [Fact]
    public void AFolderPickerThatFailsStillLetsGo() => RunOnSta(() =>
    {
        using var rig = new Rig();
        using var records = new RecordsPageTests.Rig();
        using var link = new RecordsGuardLink(rig.Guards, records.Model);
        records.Folders.WhileOpen = () => throw new InvalidOperationException("The dialog failed.");

        records.Model.ChangeFolderCommand.Execute(null);

        Assert.False(records.Model.IsDialogOpen);
        Assert.False(rig.Machine.Guards.DialogOpen);
    });

    // ---- notes ------------------------------------------------------------------------------------------------

    [Fact]
    public void ANoteBeingEditedIsSavedBeforeTheIslandIsClosed() => RunOnSta(() =>
    {
        using var rig = new Rig();
        var repository = new FakeNotesRepository();
        var time = new NotesPageViewModelTests.FixedTime();
        using var service = new NotesService(repository, time, null);
        using var notes = new NotesPageViewModel(service, work => work(), new ManualTimer(), new ManualTimer(), time, null);
        using var lifetime = new NotesLifetime(rig.Island, notes);
        Wait(notes.InitializeAsync(CancellationToken.None));
        notes.NewNoteCommand.Execute(null);
        Pump(() => notes.IsEditing);
        rig.Open();
        notes.EditorText = "Half a thought";
        Assert.Equal(string.Empty, Assert.Single(repository.Stored).Text);

        rig.Watcher.Click(rig.Outside);
        rig.PassTheDelay();
        Pump(() => repository.Stored[0].Text.Length > 0);

        Assert.Equal(IslandVisualState.Collapsing, rig.Island.State); // still on its way, and the note is already safe
        Assert.Equal("Half a thought", Assert.Single(repository.Stored).Text);
    });

    // ---- when it listens --------------------------------------------------------------------------------------

    [Fact]
    public void ItListensOnlyWhileTheIslandIsFullyOpen() => RunOnSta(() =>
    {
        using var rig = new Rig();
        Assert.False(rig.Watcher.Running);

        rig.Island.Toggle();
        Assert.False(rig.Watcher.Running); // still opening
        rig.Island.CompleteExpansion();
        Assert.True(rig.Watcher.Running);

        rig.Island.SetBusy(true);
        rig.Island.SetBusy(false);
        Assert.Equal(1, rig.Watcher.Starts);

        rig.Island.Collapse();
        Assert.False(rig.Watcher.Running);
        rig.Island.CompleteCollapse();
        Assert.False(rig.Watcher.Running);
    });

    [Fact]
    public void ItStopsWhileTheWindowIsHiddenAlsoWhenAGuardKeepsThePanelOpen() => RunOnSta(() =>
    {
        using var rig = new Rig();
        rig.Open();
        rig.Watcher.Click(rig.Outside);

        rig.Window.Hide();
        Assert.False(rig.Watcher.Running);
        Assert.Null(rig.Timer.Pending);

        rig.Window.Show();
        Assert.True(rig.Watcher.Running);
    });

    [Fact]
    public void ExitStopsItAndLetsGoOfEverything() => RunOnSta(() =>
    {
        using var rig = new Rig();
        rig.Open();
        rig.Watcher.Click(rig.Outside);

        rig.Controller.Dispose();
        rig.Controller.Dispose();

        Assert.False(rig.Watcher.Running);
        Assert.Equal(0, rig.Watcher.Listeners);
        Assert.Null(rig.Timer.Pending);
        rig.Island.Collapse();
        rig.Island.CompleteCollapse();
        rig.Open();
        Assert.False(rig.Watcher.Running);
    });

    [Fact]
    public void AClickReportedJustAfterItStoppedIsIgnored() => RunOnSta(() =>
    {
        using var rig = new Rig();
        rig.Open();
        rig.Island.Collapse();

        rig.Watcher.Click(rig.Outside);

        Assert.Null(rig.Timer.Pending);
    });

    [Fact]
    public void AWatcherThatCannotStartLeavesTheIslandOpenAndIsTriedAgainNextTime() => RunOnSta(() =>
    {
        using var rig = new Rig();
        rig.Watcher.Refuse = true;
        rig.Open();
        rig.Watcher.Click(rig.Outside);
        Assert.Null(rig.Timer.Pending);
        Assert.Equal(IslandVisualState.Expanded, rig.Island.State);

        rig.Watcher.Refuse = false;
        rig.Island.Collapse();
        rig.Island.CompleteCollapse();
        rig.Open();
        Assert.True(rig.Watcher.Running);
    });

    [Fact]
    public void TheSwitchAppliesAtOnceInBothDirections() => RunOnSta(() =>
    {
        using var rig = new Rig(autoCollapse: false);
        rig.Open();
        Assert.False(rig.Watcher.Running);

        rig.SetAutoCollapse(true);
        Assert.True(rig.Watcher.Running);
        rig.Watcher.Click(rig.Outside);

        rig.SetAutoCollapse(false);
        Assert.False(rig.Watcher.Running);
        Assert.Null(rig.Timer.Pending);
        Assert.False(rig.Island.IsAutoCollapsePending);
        Assert.Equal(IslandVisualState.Expanded, rig.Island.State);

        Assert.True(rig.Island.Collapse()); // Escape and a click on the island work either way
    });

    [Fact]
    public void TheOutlineIsThePillAndNotTheWholeWindow() => RunOnSta(() =>
    {
        using var rig = new Rig();
        rig.Window.UpdateLayout();
        var open = rig.Window.Outline()!;
        rig.Window.ResetPill(idle: true, 160, 36);
        rig.Window.UpdateLayout();
        var pill = rig.Window.Outline()!;

        Assert.True(open.Width > pill.Width && open.Height > pill.Height);
        Assert.True(open.Contains(pill));
        rig.Window.Hide();
        Assert.Null(rig.Window.Outline());
    });

    // ---- real buttons, on request only ------------------------------------------------------------------------

    [Fact]
    public void ARealClickInAnotherAppClosesTheRealIsland() => RunOnSta(() =>
    {
        if (string.IsNullOrEmpty(Environment.GetEnvironmentVariable("LUNAR_REAL_POINTER")))
            Assert.Skip("Moves the real pointer. Set LUNAR_REAL_POINTER=1 to run it.");

        SetThreadDpiAwarenessContext(-4); // as the application's manifest does; this thread ends with the test
        const string script = "Add-Type -AssemblyName System.Windows.Forms; $f = New-Object Windows.Forms.Form; $f.Text = 'Lunar island click test'; "
            + "$f.TopMost = $true; $f.StartPosition = 'Manual'; $f.SetBounds(200, 520, 260, 180); [void]$f.ShowDialog()";
        using var app = Process.Start(new ProcessStartInfo("powershell.exe") { ArgumentList = { "-NoProfile", "-WindowStyle", "Hidden", "-Command", script }, UseShellExecute = false, CreateNoWindow = true })!;
        GetCursorPos(out var before);
        try
        {
            nint other = 0;
            Pump(() => (other = FindWindow(null, "Lunar island click test")) != 0 && IsWindowVisible(other), 20);
            GetWindowRect(other, out var rect);
            var target = new PixelPoint((rect.Left + rect.Right) / 2, (rect.Top + rect.Bottom) / 2);

            var settings = new SettingsService(new DuplicateDisplayHiderTests.Repository());
            settings.LoadAsync(CancellationToken.None).GetAwaiter().GetResult();
            var dispatcher = Dispatcher.CurrentDispatcher;
            var machine = new TransitionIsland(Lunar.Desktop.Composition.SystemClock.Instance);
            var island = new IslandViewModel(machine);
            var box = new TextBox();
            var window = new IslandWindow { DataContext = island, Left = 700, Top = 10, Width = 380, Height = 320, ViewContent = box };
            window.Show();
            using var watcher = new WindowsPointerClickWatcher();
            using var controller = new OutsideClickController(window, island, watcher, settings, new IslandGuardSet(island.SetGuards),
                new DispatcherOneShotTimer(), work => dispatcher.BeginInvoke(work));
            try
            {
                var outline = window.Outline()!;
                var inside = new PixelPoint(outline.X + outline.Width / 2, outline.Y + outline.Height / 2);
                Assert.False(outline.Contains(target));
                var someoneElse = false; // a person using this PC meanwhile: their click closes the island too, and rightly so
                watcher.Clicked += c => someoneElse |= !outline.Contains(c.Release) && (Math.Abs(c.Release.X - target.X) > 4 || Math.Abs(c.Release.Y - target.Y) > 4);
                void SkipIfDisturbed()
                {
                    if (someoneElse)
                        Assert.Skip("Someone else clicked during the test. Run it again without touching the mouse.");
                }


                // A drag from the other app to the island, then a click inside: it stays open.
                island.Toggle();
                island.CompleteExpansion();
                Drag(target, inside);
                PumpFor(600);
                ClickAt(inside);
                PumpFor(600);
                SkipIfDisturbed();
                Assert.Equal(IslandVisualState.Expanded, island.State);

                // Typing in the island: the focus is a guard, and a click in the other app takes it away and closes the island.
                NonActivatingWindowStyle.Remove(new WindowInteropHelper(window).Handle);
                ClickAt(inside);
                Pump(() => window.IsKeyboardFocusWithin);
                Assert.True(machine.Guards.FocusInside);
                ClickAt(target);
                var clock = Stopwatch.StartNew();
                Pump(() => island.State == IslandVisualState.Collapsing);
                SkipIfDisturbed();
                Assert.InRange(clock.ElapsedMilliseconds, 200, 1500);
                Assert.False(machine.Guards.FocusInside);
            }
            finally
            {
                window.Close();
            }
        }
        finally
        {
            SetCursorPos(before.X, before.Y);
            app.Kill();
            app.WaitForExit();
        }
    });

    private static void ClickAt(PixelPoint point)
    {
        SetCursorPos(point.X, point.Y);
        PumpFor(50);
        mouse_event(0x02, 0, 0, 0, 0);
        mouse_event(0x04, 0, 0, 0, 0);
    }

    private static void Drag(PixelPoint from, PixelPoint to)
    {
        SetCursorPos(from.X, from.Y);
        PumpFor(50);
        mouse_event(0x02, 0, 0, 0, 0);
        PumpFor(50);
        SetCursorPos(to.X, to.Y);
        PumpFor(50);
        mouse_event(0x04, 0, 0, 0, 0);
    }

    private static void Wait(Task task)
    {
        Pump(() => task.IsCompleted);
        task.GetAwaiter().GetResult();
    }

    private static void PumpFor(int milliseconds)
    {
        var clock = Stopwatch.StartNew();
        Pump(() => clock.ElapsedMilliseconds >= milliseconds);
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
                SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext(Dispatcher.CurrentDispatcher));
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

    [StructLayout(LayoutKind.Sequential)]
    private struct NativePoint
    {
        public int X;
        public int Y;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct NativeRect
    {
        public int Left;
        public int Top;
        public int Right;
        public int Bottom;
    }

    [DllImport("user32.dll")]
    private static extern nint SetThreadDpiAwarenessContext(nint context);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetCursorPos(out NativePoint point);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetCursorPos(int x, int y);

    [DllImport("user32.dll")]
    private static extern void mouse_event(uint flags, int x, int y, int data, nint extra);

    [DllImport("user32.dll", EntryPoint = "FindWindowW", CharSet = CharSet.Unicode)]
    private static extern nint FindWindow(string? className, string windowName);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool IsWindowVisible(nint window);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetWindowRect(nint window, out NativeRect rect);
}
