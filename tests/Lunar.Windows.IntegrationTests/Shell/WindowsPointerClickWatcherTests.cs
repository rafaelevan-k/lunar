using System.Collections.Concurrent;
using System.Diagnostics;
using System.Runtime.InteropServices;
using Lunar.Application.Abstractions.Diagnostics;
using Lunar.Application.Shell.Models;
using Lunar.Domain.Shared;
using Lunar.Windows.Shell;
using Xunit;

namespace Lunar.Windows.IntegrationTests.Shell;

/// <summary>
/// The click watcher against Windows (ADR-0030, BE-53). The tests that press real buttons move the pointer, so they run
/// only when LUNAR_REAL_POINTER is set; they click on a small window of their own and put the pointer back.
/// </summary>
public sealed class WindowsPointerClickWatcherTests(ITestOutputHelper output)
{
    private readonly RecordingLog _log = new();

    // ---- lifetime and failures --------------------------------------------------------------------------------

    [Fact]
    public void RepeatedStartAndStopLeavesNoThreadAndNoRegistration()
    {
        using var watcher = new WindowsPointerClickWatcher(_log);
        var threads = new List<Thread>();
        for (var i = 0; i < 50; i++)
        {
            Assert.True(watcher.Start().IsSuccess);
            Assert.True(RawMouseNative.IsMouseRegistered());
            threads.Add(watcher.ListenerThread!);
            watcher.Stop();
            Assert.False(RawMouseNative.IsMouseRegistered());
        }

        Assert.Equal(50, threads.Distinct().Count());
        Assert.All(threads, t => Assert.True(t.Join(TimeSpan.FromSeconds(5)), "A listener thread is still running."));
        Assert.Empty(_log.Events);
    }

    [Fact]
    public void AnEndingRunNeverRemovesTheRegistrationOfTheNextOne()
    {
        using var watcher = new WindowsPointerClickWatcher(_log);
        Assert.True(watcher.Start().IsSuccess);
        var first = watcher.ListenerThread!;
        watcher.Stop();
        Assert.True(watcher.Start().IsSuccess);

        Assert.True(first.Join(TimeSpan.FromSeconds(5)));

        Assert.True(RawMouseNative.IsMouseRegistered());
        Assert.True(watcher.ListenerThread!.IsAlive);
    }

    [Fact]
    public void StartingTwiceAndStoppingTwiceIsHarmless()
    {
        using var watcher = new WindowsPointerClickWatcher(_log);
        watcher.Stop();
        Assert.True(watcher.Start().IsSuccess);
        var thread = watcher.ListenerThread;
        Assert.True(watcher.Start().IsSuccess);
        Assert.Same(thread, watcher.ListenerThread);

        watcher.Stop();
        watcher.Stop();

        Assert.False(RawMouseNative.IsMouseRegistered());
    }

    [Fact]
    public void DisposingStopsItAndALaterStartIsATypedFailure()
    {
        var watcher = new WindowsPointerClickWatcher(_log);
        Assert.True(watcher.Start().IsSuccess);
        watcher.Dispose();
        watcher.Dispose();

        Assert.True(watcher.ListenerThread!.Join(TimeSpan.FromSeconds(5)));
        Assert.False(RawMouseNative.IsMouseRegistered());
        Assert.Equal(ErrorCode.InvalidInput, watcher.Start().Error!.Code);
    }

    [Fact]
    public void AWatcherWindowsRefusesIsATypedFailureThatCanBeTriedAgain()
    {
        var registration = new RefusingRegistration();
        using var watcher = new WindowsPointerClickWatcher(registration, _log);

        Assert.Equal(ErrorCode.IoFailure, watcher.Start().Error!.Code);
        Assert.True(watcher.ListenerThread!.Join(TimeSpan.FromSeconds(5)));
        var logged = Assert.Single(_log.Events);
        Assert.Equal(("pointer.watch.failed", (ErrorCode?)ErrorCode.IoFailure), (logged.EventId, logged.Error));

        registration.Allow = true;
        Assert.True(watcher.Start().IsSuccess);
    }

    [Fact]
    public void AThrowingHandlerIsIsolatedAndTheLogHoldsNoPosition()
    {
        using var watcher = new WindowsPointerClickWatcher(_log);
        watcher.Clicked += _ => throw new InvalidOperationException("at 1234,5678 in Secret App");

        watcher.Publish(new PointerClick(new PixelPoint(1234, 5678), new PixelPoint(1234, 5678), false, 4, 4));

        var text = Assert.Single(_log.Events).ToString();
        Assert.Contains("pointer.handler.failed", text);
        Assert.DoesNotContain("1234", text);
        Assert.DoesNotContain("5678", text);
        Assert.DoesNotContain("Secret", text);
    }

    // ---- real buttons, on request only ------------------------------------------------------------------------

    [Fact]
    public void RealClicksDragsAndTapsAreReportedWhereTheyHappen()
    {
        SkipUnlessAsked();
        using var physical = new PhysicalPixels();
        using var app = new OtherApp();
        using var watcher = new WindowsPointerClickWatcher(_log);
        var clicks = new ConcurrentQueue<PointerClick>();
        watcher.Clicked += clicks.Enqueue;
        Assert.True(watcher.Start().IsSuccess);
        var at = app.Center;

        var click = Do(clicks, () => ClickAt(at));
        Assert.Equal((at, at, false, false), (click.Press, click.Release, click.IsDrag, click.OnLunarWindow));
        Assert.True(click.IsOutside(new PixelRect(700, 8, 520, 320)));

        var drag = Do(clicks, () =>
        {
            SetCursorPos(at.X, at.Y);
            mouse_event(0x02, 0, 0, 0, 0);
            Thread.Sleep(30);
            SetCursorPos(at.X + 40, at.Y);
            Thread.Sleep(30);
            mouse_event(0x04, 0, 0, 0, 0);
        });
        Assert.True(drag.IsDrag);
        Assert.Equal(at.X + 40, drag.Release.X);

        SetCursorPos(at.X + 60, at.Y + 30); // the pointer is elsewhere when the finger comes down
        var tap = Do(clicks, () => TapAt(at));
        Assert.False(tap.IsDrag);
        Assert.InRange(tap.Press.X, at.X - 1, at.X + 1);
        Assert.InRange(tap.Press.Y, at.Y - 1, at.Y + 1);

        watcher.Stop();
        Thread.Sleep(50);
        clicks.Clear();
        ClickAt(at);
        Thread.Sleep(300);
        Assert.Empty(clicks);
        Assert.Empty(_log.Events);
    }

    [Fact]
    public void ARealClickOnALunarWindowSaysSo()
    {
        SkipUnlessAsked();
        using var physical = new PhysicalPixels();
        // A window of this process, on its own thread with a message loop.
        PixelPoint at = default;
        System.Windows.Threading.Dispatcher? dispatcher = null;
        using var ready = new ManualResetEventSlim();
        var thread = new Thread(() =>
        {
            var window = new System.Windows.Window { Width = 220, Height = 140, Left = 200, Top = 420, Topmost = true, ShowActivated = false, ShowInTaskbar = false, Content = "Lunar click test" };
            window.ContentRendered += (_, _) =>
            {
                using var pixels = new PhysicalPixels();
                GetWindowRect(new System.Windows.Interop.WindowInteropHelper(window).Handle, out var rect);
                at = new PixelPoint((rect.Left + rect.Right) / 2, (rect.Top + rect.Bottom) / 2);
                ready.Set();
            };
            window.Show();
            dispatcher = window.Dispatcher;
            System.Windows.Threading.Dispatcher.Run();
        });
        thread.IsBackground = true;
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        Assert.True(ready.Wait(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken));
        try
        {
            using var watcher = new WindowsPointerClickWatcher(_log);
            var clicks = new ConcurrentQueue<PointerClick>();
            watcher.Clicked += clicks.Enqueue;
            Assert.True(watcher.Start().IsSuccess);

            Assert.True(Do(clicks, () => ClickAt(at)).OnLunarWindow);
        }
        finally
        {
            dispatcher!.InvokeShutdown();
            thread.Join();
        }
    }

    [Fact]
    public void MovingTheMouseCostsLittleProcessorTime()
    {
        SkipUnlessAsked();
        using var physical = new PhysicalPixels();
        using var app = new OtherApp();
        using var watcher = new WindowsPointerClickWatcher(_log);
        uint listener = 0;
        var clicks = new ConcurrentQueue<PointerClick>();
        watcher.Clicked += c =>
        {
            listener = GetCurrentThreadId();
            clicks.Enqueue(c);
        };
        Assert.True(watcher.Start().IsSuccess);
        Do(clicks, () => ClickAt(app.Center));

        var before = CpuOf(listener);
        var clock = Stopwatch.StartNew();
        var moves = 0;
        while (clock.Elapsed < TimeSpan.FromSeconds(10))
        {
            // About 1,000 reports a second, as from a fast gaming mouse; the pointer only trembles by one pixel.
            for (; moves < clock.Elapsed.TotalMilliseconds; moves++)
                mouse_event(0x01, moves % 2 == 0 ? 1 : -1, 0, 0, 0);
            Thread.Sleep(1);
        }

        var cpu = CpuOf(listener) - before;
        var percent = cpu.TotalMilliseconds / clock.Elapsed.TotalMilliseconds * 100;
        output.WriteLine($"{moves} reports in {clock.Elapsed.TotalSeconds:F1} s: {cpu.TotalMilliseconds:F0} ms of one processor core ({percent:F2} %).");
        Assert.True(percent < 5, $"{percent:F1} % of one core");
    }

    private static void SkipUnlessAsked()
    {
        if (string.IsNullOrEmpty(System.Environment.GetEnvironmentVariable("LUNAR_REAL_POINTER")))
            Assert.Skip("Moves the real pointer. Set LUNAR_REAL_POINTER=1 to run it.");
    }

    private static PointerClick Do(ConcurrentQueue<PointerClick> clicks, Action act)
    {
        clicks.Clear();
        GetCursorPos(out var old);
        act();
        PointerClick click = default;
        var seen = SpinWait.SpinUntil(() => clicks.TryDequeue(out click), TimeSpan.FromSeconds(3));
        SetCursorPos(old.X, old.Y);
        Assert.True(seen, "Windows reported no click.");
        return click;
    }

    private static void ClickAt(PixelPoint point)
    {
        SetCursorPos(point.X, point.Y);
        mouse_event(0x02, 0, 0, 0, 0);
        mouse_event(0x04, 0, 0, 0, 0);
    }

    private static void TapAt(PixelPoint point)
    {
        var device = CreateSyntheticPointerDevice(2, 1, 1);
        Assert.NotEqual(0, device);
        try
        {
            Thread.Sleep(300);
            var touch = new PointerTypeInfo { Type = 2, PointerType = 2, X = point.X, Y = point.Y, PointerFlags = 0x10006 };
            Assert.True(InjectSyntheticPointerInput(device, ref touch, 1));
            Thread.Sleep(50);
            touch.PointerFlags = 0x40000;
            Assert.True(InjectSyntheticPointerInput(device, ref touch, 1));
            Thread.Sleep(400);
        }
        finally
        {
            DestroySyntheticPointerDevice(device);
        }
    }

    private static TimeSpan CpuOf(uint threadId)
    {
        using var process = Process.GetCurrentProcess();
        return process.Threads.Cast<ProcessThread>().Single(t => t.Id == threadId).TotalProcessorTime;
    }

    /// <summary>The test host is not DPI aware; without this Windows scales the positions these tests use.</summary>
    private sealed class PhysicalPixels : IDisposable
    {
        private readonly nint _previous = SetThreadDpiAwarenessContext(-4);

        public void Dispose() => SetThreadDpiAwarenessContext(_previous);
    }

    /// <summary>A small window of another process: the "app next to Lunar".</summary>
    private sealed class OtherApp : IDisposable
    {
        private readonly Process _process;

        public OtherApp()
        {
            const string script = "Add-Type -AssemblyName System.Windows.Forms; $f = New-Object Windows.Forms.Form; $f.Text = 'Lunar click test'; "
                + "$f.TopMost = $true; $f.StartPosition = 'Manual'; $f.SetBounds(200, 420, 260, 180); [void]$f.ShowDialog()";
            _process = Process.Start(new ProcessStartInfo("powershell.exe") { ArgumentList = { "-NoProfile", "-WindowStyle", "Hidden", "-Command", script }, UseShellExecute = false, CreateNoWindow = true })!;
            nint window = 0;
            Assert.True(SpinWait.SpinUntil(() => (window = FindWindow(null, "Lunar click test")) != 0 && IsWindowVisible(window), TimeSpan.FromSeconds(20)), "The test window did not open.");
            Thread.Sleep(300);
            GetWindowRect(window, out var rect);
            Center = new PixelPoint((rect.Left + rect.Right) / 2, (rect.Top + rect.Bottom) / 2);
        }

        public PixelPoint Center { get; }

        public void Dispose()
        {
            _process.Kill();
            _process.WaitForExit();
            _process.Dispose();
        }
    }

    private sealed class RefusingRegistration : IRawMouseRegistration
    {
        public bool Allow { get; set; }

        public bool Register(IntPtr window) => Allow;

        public void Unregister()
        {
        }
    }

    private sealed class RecordingLog : IDiagnosticLog
    {
        public ConcurrentQueue<DiagnosticEvent> Events { get; } = new();

        public void Write(DiagnosticEvent diagnosticEvent) => Events.Enqueue(diagnosticEvent);
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Point
    {
        public int X;
        public int Y;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Rect
    {
        public int Left;
        public int Top;
        public int Right;
        public int Bottom;
    }

    /// <summary>POINTER_TYPE_INFO with a POINTER_TOUCH_INFO on x64; only the fields a plain tap needs.</summary>
    [StructLayout(LayoutKind.Explicit, Size = 152)]
    private struct PointerTypeInfo
    {
        [FieldOffset(0)]
        public int Type;

        [FieldOffset(8)]
        public int PointerType;

        [FieldOffset(20)]
        public uint PointerFlags;

        [FieldOffset(40)]
        public int X;

        [FieldOffset(44)]
        public int Y;
    }

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetCursorPos(out Point point);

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
    private static extern bool GetWindowRect(nint window, out Rect rect);

    [DllImport("user32.dll")]
    private static extern nint SetThreadDpiAwarenessContext(nint context);

    [DllImport("user32.dll")]
    private static extern nint CreateSyntheticPointerDevice(int pointerType, uint maxCount, int mode);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool InjectSyntheticPointerInput(nint device, ref PointerTypeInfo pointer, uint count);

    [DllImport("user32.dll")]
    private static extern void DestroySyntheticPointerDevice(nint device);

    [DllImport("kernel32.dll")]
    private static extern uint GetCurrentThreadId();
}
