using System;
using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Threading;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Lunar.Desktop.Shell;

namespace Lunar.Desktop;

public partial class App : System.Windows.Application
{
    private StreamWriter? evidence;
    private TrayController? tray;
    private DispatcherTimer? smokeTimer;
    private string? snapshotPath;

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        try
        {
            // FE-48, ADR-0034: the motion prototype. "--motion" is for a person; "--motion-measure <new-csv> [--screen]" writes the numbers.
            if (e.Args.Length > 0 && e.Args[0].StartsWith("--motion", StringComparison.Ordinal))
            {
                StartMotion(e.Args);
                return;
            }

            // FE-70: "--dock A|B|C dark|light <transparency> [folder [light|dark|moving]]": the last word puts a made-up background behind it.
            if (e.Args.Length > 3 && e.Args[0] == "--dock")
            {
                var stage = e.Args.Length > 5 ? e.Args[5] : "";
                MainWindow = new Spike.DockLook.DockWindow(e.Args[1][0], e.Args[2] == "dark", double.Parse(e.Args[3], System.Globalization.CultureInfo.InvariantCulture), e.Args.Length > 4 ? e.Args[4] : null, stage);
                if (stage.Length > 0)
                {
                    var behind = new Spike.DockLook.StageWindow(stage == "light", stage == "moving");
                    behind.Show();
                    MainWindow.Closed += (_, _) => behind.Close();
                }

                MainWindow.Show();
                return;
            }

            // Startup is the sole composition root. Constructor injection, no service locator.
            var smoke = e.Args.Length == 2 && e.Args[0] == "--smoke";
            if (e.Args.Length != 0 && !smoke) throw new ArgumentException("Use --smoke <new-jsonl-file>");
            if (smoke)
            {
                evidence = new StreamWriter(new FileStream(e.Args[1], FileMode.CreateNew, FileAccess.Write, FileShare.Read));
                snapshotPath = Path.ChangeExtension(e.Args[1], ".png");
            }
            DispatcherUnhandledException += OnDispatcherFailure;
            var window = new SpikeWindow(Record);
            MainWindow = window;
            tray = new TrayController(window, () => Shutdown());
            window.Show();
            if (smoke)
            {
                smokeTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(5) };
                smokeTimer.Tick += OnSmokeComplete;
                smokeTimer.Start();
            }
        }
        catch (Exception ex)
        {
            Record("StartupFailed", new { ErrorType = ex.GetType().Name, HResult = $"0x{ex.HResult:X8}" });
            Shutdown(1);
        }
    }

    private async void StartMotion(string[] args)
    {
        if (args[0] == "--motion-strips")
        {
            ShutdownMode = ShutdownMode.OnExplicitShutdown; // the first island would count as the main window
            await Spike.Motion.MotionMeasurement.DrawStripsAsync(args[1]);
            Shutdown();
            return;
        }

        var measure = args[0] == "--motion-measure";
        MainWindow = new Spike.Motion.MotionPanel(controls: !measure);
        MainWindow.Show();
        if (!measure) return;
        try
        {
            await Spike.Motion.MotionMeasurement.RunAsync(args[1], watchScreen: args.Length > 2 && args[2] == "--screen");
            Shutdown();
        }
        catch (Exception ex)
        {
            File.WriteAllText(args[1] + ".error.txt", ex.ToString());
            Shutdown(1);
        }
    }

    private void OnSmokeComplete(object? sender, EventArgs e)
    {
        smokeTimer?.Stop();
        if (MainWindow is not null && snapshotPath is not null)
        {
            var dpi = VisualTreeHelper.GetDpi(MainWindow);
            var bitmap = new RenderTargetBitmap((int)Math.Ceiling(MainWindow.ActualWidth * dpi.DpiScaleX),
                (int)Math.Ceiling(MainWindow.ActualHeight * dpi.DpiScaleY), dpi.PixelsPerInchX, dpi.PixelsPerInchY,
                PixelFormats.Pbgra32);
            bitmap.Render(MainWindow);
            var encoder = new PngBitmapEncoder();
            encoder.Frames.Add(BitmapFrame.Create(bitmap));
            using var output = new FileStream(snapshotPath, FileMode.CreateNew, FileAccess.Write);
            encoder.Save(output);
            Record("WpfRenderSnapshot", new { bitmap.PixelWidth, bitmap.PixelHeight });
        }
        Record("SmokeIntervalElapsed", new { Seconds = 5 });
        Shutdown();
    }

    private void OnDispatcherFailure(object sender, DispatcherUnhandledExceptionEventArgs e)
    {
        Record("DispatcherFailed", new { ErrorType = e.Exception.GetType().Name, HResult = $"0x{e.Exception.HResult:X8}" });
        e.Handled = true;
        Shutdown(1);
    }

    private void Record(string operation, object result)
    {
        if (evidence is null) return;
        evidence.WriteLine(JsonSerializer.Serialize(new { Timestamp = DateTimeOffset.UtcNow, Operation = operation, Result = result }));
        evidence.Flush();
    }

    protected override void OnExit(ExitEventArgs e)
    {
        if (smokeTimer is not null)
        {
            smokeTimer.Stop();
            smokeTimer.Tick -= OnSmokeComplete;
        }
        tray?.Dispose();
        Record("Exit", new { e.ApplicationExitCode, TrayDisposed = tray?.IsDisposed });
        DispatcherUnhandledException -= OnDispatcherFailure;
        evidence?.Dispose();
        base.OnExit(e);
    }
}
