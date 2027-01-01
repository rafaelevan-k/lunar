using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Lunar.Desktop.Spike.Motion;

/// <summary>Opens and closes each stand-in 20 times and writes one line per method, outline, size and direction (ADR-0034 §4).</summary>
internal static class MotionMeasurement
{
    private const int Times = 20;

    public static async Task RunAsync(string path, bool watchScreen)
    {
        using var file = new StreamWriter(new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.Read));
        file.WriteLine("scale;outline;method;direction;frames;medianMs;p95Ms;maxMs;within20Percent;over50;firstFrameMs;movementMs;screenChanges;screenP95Ms;screenMaxMs;verdict");
        foreach (var scale in new[] { 1.0, 1.5, 2.0 })
        foreach (var notch in new[] { false, true })
        foreach (var method in Enum.GetValues<MotionMethod>())
            await MeasureAsync(file, scale, notch, method, watchScreen);
    }

    /// <summary>One picture per outline: a row per method and direction, a column per moment.</summary>
    public static async Task DrawStripsAsync(string folder)
    {
        int[] times = [0, 60, 120, 180, 240, 300, 360, 480];
        foreach (var notch in new[] { false, true })
        {
            var rows = new List<List<RenderTargetBitmap>>();
            foreach (var method in Enum.GetValues<MotionMethod>())
            {
                var island = new MotionIsland(method, notch, reduced: false, 1) { Left = -20000, Top = -20000 };
                island.Show();
                await Task.Delay(300);
                rows.Add(island.Strip(times));
                rows.Add(island.Strip(times));
                island.Close();
            }

            const double shrink = 0.45;
            var visual = new DrawingVisual();
            var cell = new Size((rows[0][0].PixelWidth * shrink) + 6, (rows[0][0].PixelHeight * shrink) + 6);
            using (var draw = visual.RenderOpen())
            {
                draw.DrawRectangle(Brushes.LightSteelBlue, null, new Rect(0, 0, cell.Width * times.Length, cell.Height * rows.Count));
                for (var y = 0; y < rows.Count; y++)
                for (var x = 0; x < times.Length; x++)
                    draw.DrawImage(rows[y][x], new Rect(x * cell.Width, y * cell.Height, cell.Width - 6, cell.Height - 6));
            }

            var bitmap = new RenderTargetBitmap((int)(cell.Width * times.Length), (int)(cell.Height * rows.Count), 96, 96, PixelFormats.Pbgra32);
            bitmap.Render(visual);
            var encoder = new PngBitmapEncoder();
            encoder.Frames.Add(BitmapFrame.Create(bitmap));
            using var file = File.Create(Path.Combine(folder, notch ? "strip-notch.png" : "strip-pill.png"));
            encoder.Save(file);
        }
    }

    private static async Task MeasureAsync(StreamWriter file, double scale, bool notch, MotionMethod method, bool watchScreen)
    {
        var real = VisualTreeHelper.GetDpi(System.Windows.Application.Current.MainWindow).DpiScaleX;
        var island = new MotionIsland(method, notch, reduced: false, scale / real);
        island.Left = (SystemParameters.PrimaryScreenWidth - island.Width) / 2;
        island.Top = 0;
        island.Show();
        await Task.Delay(400);
        await MoveAsync(island); // once, unmeasured: everything is loaded
        await MoveAsync(island);

        ScreenWatcher? watcher = null;
        if (watchScreen)
        {
            // Beside the eyes, inside the pill, from just under the closed pill to the bottom: the lower edge passes every pixel of it.
            var from = island.PointToScreen(new Point((island.Width / 2) + (40 * scale / real), 42 * scale / real));
            watcher = new ScreenWatcher((int)from.X, (int)from.Y, (int)(290 * scale));
            watcher.Start();
        }

        var opening = new Result();
        var closing = new Result();
        for (var i = 0; i < Times * 2; i++)
        {
            watcher?.Take();
            await MoveAsync(island);
            (island.IsOpen ? opening : closing).Add(island, watcher?.Take());
        }

        watcher?.Dispose();
        island.Close();
        foreach (var (direction, result) in new[] { ("open", opening), ("close", closing) })
            file.WriteLine(string.Create(CultureInfo.InvariantCulture, $"{scale * 100:0};{(notch ? "Notch" : "Pill")};{method};{direction};{result.Describe()}"));
        file.Flush();
    }

    private static async Task MoveAsync(MotionIsland island)
    {
        var done = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        void Finish() => done.TrySetResult();
        island.Finished += Finish;
        island.Toggle();
        await done.Task;
        island.Finished -= Finish;
        await Task.Delay(120);
    }

    private sealed class Result
    {
        private readonly List<double> _frames = [];
        private readonly List<double> _first = [];
        private readonly List<double> _lengths = [];
        private readonly List<double> _screen = [];
        private int _screenChanges;

        public void Add(MotionIsland island, List<double>? screen)
        {
            _frames.AddRange(island.Frames);
            _first.Add(island.FirstFrame);
            _lengths.Add(island.Frames.Sum());
            if (screen is null)
                return;
            _screenChanges += screen.Count + 1;
            _screen.AddRange(screen);
        }

        public string Describe()
        {
            var within = 100.0 * _frames.Count(f => f <= 20) / _frames.Count;
            var over = _frames.Count(f => f > 50);
            var pass = within >= 95 && over == 0;
            return string.Create(CultureInfo.InvariantCulture,
                $"{_frames.Count};{At(_frames, 0.5):0.0};{At(_frames, 0.95):0.0};{_frames.Max():0.0};{within:0.0};{over};{At(_first, 0.5):0.0};{At(_lengths, 0.5):0};")
                + (_screen.Count == 0 ? ";;;" : string.Create(CultureInfo.InvariantCulture, $"{_screenChanges / _first.Count};{At(_screen, 0.95):0.0};{_screen.Max():0.0};"))
                + (pass ? "PASS" : "FAIL");
        }

        private static double At(List<double> values, double part)
        {
            var sorted = values.Order().ToList();
            return sorted[Math.Min(sorted.Count - 1, (int)(part * sorted.Count))];
        }
    }
}
