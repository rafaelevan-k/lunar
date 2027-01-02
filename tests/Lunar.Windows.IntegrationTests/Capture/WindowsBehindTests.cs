using System.Diagnostics;
using System.Runtime.ExceptionServices;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Lunar.Application.Shell.Models;
using Lunar.Windows.Capture;
using Lunar.Windows.Shell;
using Xunit;

namespace Lunar.Windows.IntegrationTests.Capture;

/// <summary>These read the screen and the use of the processor, so no other test shows a window or works meanwhile.</summary>
[CollectionDefinition(nameof(WindowsBehindTests), DisableParallelization = true)]
public sealed class RealScreenCollection;

/// <summary>ADR-0051 on real windows: what is behind is the picture the screen would show without the windows that are left out. Nothing of the screen is kept.</summary>
[Collection(nameof(WindowsBehindTests))]
public sealed class WindowsBehindTests(ITestOutputHelper output)
{
    private const int Close = 3; // rounding on the way through the compositor

    [Fact]
    public void ItIsTheScreenWithoutTheWindowsThatAreLeftOut() => RunSta(() =>
    {
        var stage = Noise(framed: true);
        try
        {
            var area = Inside(stage);
            var expected = Screen(area);
            var own = Plain(Brushes.Magenta, area);
            try
            {
                Assert.True(Same(Screen(area), expected) < 0.1, "The test window does not cover the stage, so it cannot show that it is left out.");
                var handle = new WindowInteropHelper(own).Handle;
                using var behind = new WindowsBehind(window => window == handle);
                var seen = new int[area.Width * area.Height];

                Assert.True(OnItsThread(() => behind.Copy(area, seen), behind));

                var same = Same(seen, expected);
                Assert.True(same >= 0.995, $"{same:P1} is right, {seen.Count(pixel => (pixel & 0xFFFFFF) == 0) / (double)seen.Length:P1} is black, {System.Environment.OSVersion.Version}, {stage.ActualWidth} x {stage.ActualHeight}");
            }
            finally
            {
                own.Close();
            }
        }
        finally
        {
            stage.Close();
        }
    });

    [Fact]
    public void ItFollowsAWindowThatMovesAWindowThatComesAndAnotherPart() => RunSta(() =>
    {
        var stage = Noise(framed: false);
        var area = Inside(stage);
        var half = new PixelRect(area.X, area.Y, area.Width / 2, area.Height);
        var over = Plain(Brushes.Blue, half);
        var worker = new Worker();
        try
        {
            var seen = new int[area.Width * area.Height];
            bool Left(int colour) => (seen[(area.Width * 10) + 10] & 0xFFFFFF) == colour;
            bool Right(int colour) => (seen[(area.Width * 10) + area.Width - 10] & 0xFFFFFF) == colour;
            worker.Look(area, seen);
            Assert.True(Left(0x0000FF) && !Right(0x0000FF));

            over.Left += over.Width;
            Pump(150);
            worker.Look(area, seen);
            Assert.True(!Left(0x0000FF) && Right(0x0000FF));

            over.Close();
            Pump(400);
            worker.Look(area, seen);
            Assert.InRange(Same(seen, Screen(area)), 0.995, 1);

            var part = new PixelRect(area.X + 30, area.Y + 20, 200, 60);
            var small = new int[part.Width * part.Height];
            worker.Look(part, small);
            Assert.InRange(Same(small, Screen(part)), 0.995, 1);
        }
        finally
        {
            worker.Dispose();
            stage.Close();
        }
    });

    [Fact]
    public void TheWatcherThatHidesEveryWindowDoesNotBlackenIt() => RunSta(() =>
    {
        var stage = Noise(framed: false);
        using var watch = new WindowsCaptureExclusion().ExcludeEveryNewWindow().Value;
        var worker = new Worker();
        try
        {
            var area = Inside(stage);
            var seen = new int[area.Width * area.Height];
            worker.Look(area, seen);
            Pump(300); // the watcher hears of the helper window only now
            worker.Look(area, seen);
            Assert.InRange(Same(seen, Screen(area)), 0.995, 1);
        }
        finally
        {
            worker.Dispose();
            stage.Close();
        }
    });

    [Fact]
    public void ThePictureForTheTranslationHasNoLunarWindowThatIsInScreenshots() => RunSta(() =>
    {
        var stage = Noise(framed: false);
        try
        {
            var area = Inside(stage);
            var dock = Plain(Brushes.Magenta, area);
            Assert.Contains(Screen(area), pixel => (pixel & 0xFFFFFF) == 0xFF00FF);
            var native = new User32CaptureAffinity();
            stage.Dispatcher.Invoke(() => { });
            int[] seen;
            using (WindowsCaptureExclusion.LeaveOutFor(native))
                seen = Screen(area);

            Assert.DoesNotContain(seen, pixel => (pixel & 0xFFFFFF) == 0xFF00FF);
            Pump(200);
            Assert.Contains(Screen(area), pixel => (pixel & 0xFFFFFF) == 0xFF00FF); // it is back in screenshots
            dock.Close();
        }
        finally
        {
            stage.Close();
        }
    });

    [Fact]
    public void ALookCostsLittle() => RunSta(() =>
    {
        var stage = Noise(framed: false);
        using var worker = new Worker();
        try
        {
            var area = Inside(stage);
            var seen = new int[area.Width * area.Height];
            worker.Look(area, seen);
            var before = Process.GetCurrentProcess().TotalProcessorTime;
            var clock = Stopwatch.StartNew();
            for (var i = 0; i < 60; i++)
                worker.Look(area, seen);
            var processor = (Process.GetCurrentProcess().TotalProcessorTime - before).TotalMilliseconds / 60;
            output.WriteLine($"{area.Width} x {area.Height}: {clock.Elapsed.TotalMilliseconds / 60:0.0} ms a look, {processor:0.0} ms of the processor");
            Assert.InRange(processor, 0, 12);
        }
        finally
        {
            stage.Close();
        }
    });

    private static double Same(int[] one, int[] other)
    {
        var same = 0;
        for (var i = 0; i < one.Length; i++)
        {
            var (a, b) = (one[i], other[i]);
            if (Math.Abs((a & 255) - (b & 255)) <= Close && Math.Abs(((a >> 8) & 255) - ((b >> 8) & 255)) <= Close && Math.Abs(((a >> 16) & 255) - ((b >> 16) & 255)) <= Close)
                same++;
        }

        return (double)same / one.Length;
    }

    // A picture in which a shift of one pixel would be seen.
    private static Window Noise(bool framed)
    {
        var random = new Random(7);
        var pixels = new int[800 * 400];
        for (var i = 0; i < pixels.Length; i++)
            pixels[i] = random.Next(0x1000000);
        var image = new Image { Source = BitmapSource.Create(800, 400, 96, 96, PixelFormats.Bgr32, null, pixels, 800 * 4), Stretch = Stretch.Fill, SnapsToDevicePixels = true };
        RenderOptions.SetBitmapScalingMode(image, BitmapScalingMode.NearestNeighbor);
        var window = new Window
        {
            WindowStyle = framed ? WindowStyle.SingleBorderWindow : WindowStyle.None,
            ResizeMode = framed ? ResizeMode.CanResize : ResizeMode.NoResize,
            Content = image,
            Left = 200,
            Top = 200,
            Width = 800,
            Height = 300,
            Topmost = true,
            ShowActivated = false,
            ShowInTaskbar = false,
            WindowStartupLocation = WindowStartupLocation.Manual
        };
        window.Show();
        Pump(600); // it fades in
        return window;
    }

    private static Window Plain(Brush brush, PixelRect place)
    {
        var window = new Window
        {
            WindowStyle = WindowStyle.None,
            ResizeMode = ResizeMode.NoResize,
            AllowsTransparency = true,
            Background = brush,
            Topmost = true,
            ShowActivated = false,
            ShowInTaskbar = false,
            WindowStartupLocation = WindowStartupLocation.Manual
        };
        var dpi = VisualTreeHelper.GetDpi(window);
        (window.Left, window.Top, window.Width, window.Height) = (place.X / dpi.DpiScaleX, place.Y / dpi.DpiScaleY, place.Width / dpi.DpiScaleX, place.Height / dpi.DpiScaleY);
        window.Show();
        Pump(300);
        return window;
    }

    // The middle of the picture in it, in pixels.
    private static PixelRect Inside(Window window)
    {
        var image = (FrameworkElement)window.Content;
        var from = image.PointToScreen(new Point(40, 40));
        return new PixelRect((int)from.X, (int)from.Y, 640, 160);
    }

    private static int[] Screen(PixelRect area)
    {
        using var bitmap = new System.Drawing.Bitmap(area.Width, area.Height);
        using (var graphics = System.Drawing.Graphics.FromImage(bitmap))
            graphics.CopyFromScreen(area.X, area.Y, 0, 0, bitmap.Size);
        var bits = bitmap.LockBits(new System.Drawing.Rectangle(0, 0, area.Width, area.Height), System.Drawing.Imaging.ImageLockMode.ReadOnly, System.Drawing.Imaging.PixelFormat.Format32bppRgb);
        var pixels = new int[area.Width * area.Height];
        Marshal.Copy(bits.Scan0, pixels, 0, pixels.Length);
        bitmap.UnlockBits(bits);
        return pixels;
    }

    private static bool OnItsThread(Func<bool> look, WindowsBehind behind) => Task.Run(() =>
    {
        try
        {
            return look();
        }
        finally
        {
            behind.Dispose();
        }
    }).GetAwaiter().GetResult();

    /// <summary>One thread for all looks, as in the app. What is this process's own counts as behind here, because the stage is.</summary>
    private sealed class Worker : IDisposable
    {
        private readonly System.Collections.Concurrent.BlockingCollection<Action> _work = [];
        private readonly Thread _thread;
        private readonly WindowsBehind _behind = new(_ => false);

        public Worker()
        {
            _thread = new Thread(() =>
            {
                foreach (var work in _work.GetConsumingEnumerable())
                    work();
                _behind.Dispose();
            });
            _thread.Start();
        }

        public void Look(PixelRect area, int[] pixels)
        {
            var done = new TaskCompletionSource<bool>();
            _work.Add(() => done.SetResult(_behind.Copy(area, pixels)));
            Assert.True(done.Task.GetAwaiter().GetResult());
        }

        public void Dispose()
        {
            _work.CompleteAdding();
            _thread.Join(3000);
        }
    }

    private static void Pump(int milliseconds)
    {
        var end = System.Environment.TickCount64 + milliseconds;
        while (System.Environment.TickCount64 < end)
        {
            Dispatcher.CurrentDispatcher.Invoke(() => { }, DispatcherPriority.ContextIdle);
            Thread.Sleep(5);
        }
    }

    private static void RunSta(Action work)
    {
        ExceptionDispatchInfo? failure = null;
        var thread = new Thread(() =>
        {
            try
            {
                work();
            }
            catch (Exception ex)
            {
                failure = ExceptionDispatchInfo.Capture(ex);
            }
            finally
            {
                Dispatcher.CurrentDispatcher.InvokeShutdown();
            }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();
        failure?.Throw();
    }
}
