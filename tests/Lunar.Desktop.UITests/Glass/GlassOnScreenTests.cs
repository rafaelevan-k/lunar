using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using Lunar.Application.Settings.Models;
using Lunar.Application.Shell.Models;
using Lunar.Desktop.Features.Dock;
using Lunar.Desktop.Glass;
using Lunar.Desktop.UITests.Features;
using Lunar.Windows.Capture;
using Xunit;
using static Lunar.Desktop.UITests.Shell.IslandLookTests;

namespace Lunar.Desktop.UITests.Glass;

/// <summary>Real glass over a made-up picture on the real screen: LUNAR_SHOTS=&lt;folder&gt;. For some seconds it covers a part of the screen.</summary>
public sealed class GlassOnScreenTests
{
    internal static string? Folder => System.Environment.GetEnvironmentVariable("LUNAR_SHOTS") is { Length: > 0 } folder ? folder : null;

    [Theory]
    [InlineData("Dark", 0)]
    [InlineData("Dark", 60)]
    [InlineData("Dark", 100)]
    [InlineData("Light", 0)]
    [InlineData("Light", 60)]
    [InlineData("Light", 100)]
    public void Dock(string theme, int transparency)
    {
        if (Folder is null)
            Assert.Skip("Draws on the real screen; set LUNAR_SHOTS.");
        RunOnSta(() =>
        {
            using var stage = new Stage(200, 300, 900, 200);
            var settings = new Lunar.Application.Settings.SettingsService(new SettingsWindowTests.Repository { Stored = LunarSettings.Defaults with { Dock = new DockSettings { Pins = "mail|web|music|notes" } } });
            settings.LoadAsync(CancellationToken.None).GetAwaiter().GetResult();
            SynchronizationContext.SetSynchronizationContext(new System.Windows.Threading.DispatcherSynchronizationContext());
            var ui = System.Windows.Threading.Dispatcher.CurrentDispatcher;
            var apps = new DockRig.FakeApps { Windows = [new(1, "web", "A page", false, true), new(2, "music", "A song", false, false), new(3, "plain", "No picture", false, false)] };
            using var model = new DockViewModel(settings, apps, apps, new DockRig.FakePanels(), work => ui.BeginInvoke(work));
            var window = new DockWindow { DataContext = model };
            model.Start();
            DockRig.Until(() => model.Settled.IsCompleted);
            Rest(200);
            Shoot(stage, window, theme, () =>
            {
                window.Attach(new GlassBackdrop(Without(window), window));
                window.SetLook(transparency, solid: false);
                var width = window.WantedWidth();
                var dpi = VisualTreeHelper.GetDpi(window);
                window.MoveTo(new PixelRect((int)((200 + 450 - (width / 2)) * dpi.DpiScaleX), (int)((300 + 190 - DockLayout.WindowHeight) * dpi.DpiScaleY), 1, 1), width);
            }, () => window.Glass.ShowsGlass, System.IO.Path.Combine(Folder!, $"dock-{theme}-{transparency}.png"));
        });
    }

    [Theory]
    [InlineData("Dark", 0)]
    [InlineData("Dark", 60)]
    [InlineData("Dark", 100)]
    [InlineData("Light", 0)]
    [InlineData("Light", 60)]
    [InlineData("Light", 100)]
    [InlineData("Dark", 0, true)]
    [InlineData("Dark", 60, true)]
    [InlineData("Dark", 100, true)]
    [InlineData("Light", 0, true)]
    [InlineData("Light", 60, true)]
    [InlineData("Light", 100, true)]
    public void Tray(string theme, int transparency, bool downloads = false)
    {
        if (Folder is null)
            Assert.Skip("Draws on the real screen; set LUNAR_SHOTS.");
        RunOnSta(() =>
        {
            using var stage = new Stage(200, 300, 700, 240);
            using var rig = new TrayRig(on: false, tray: new TraySettings { BrowserDownloads = downloads, SteamDownloads = downloads });
            using var model = rig.NewModel();
            model.Resume();
            rig.Power.Tell(new(true, 62));
            if (downloads)
                rig.Downloads.Tell(new(new(2, 34_000_000, 120_000_000, 6_000_000, false, false), new(1, 5_300_000_000, 48_000_000_000, 41_000_000, false, true)));
            var window = new Lunar.Desktop.Features.Tray.TrayWindow { DataContext = model };
            Shoot(stage, window, theme, () =>
            {
                window.Attach(new GlassBackdrop(Without(window), window));
                window.SetLook(transparency, solid: false);
                var dpi = VisualTreeHelper.GetDpi(window);
                window.MoveTo(new PixelRect((int)(320 * dpi.DpiScaleX), (int)(320 * dpi.DpiScaleY), 1, 1), Lunar.Desktop.Features.Tray.TrayLayout.WindowWidth);
            }, () => window.Glass.ShowsGlass, System.IO.Path.Combine(Folder!, $"tray{(downloads ? "-downloads" : "")}-{theme}-{transparency}.png"));
        });
    }

    [Theory]
    [InlineData("Dark", TrayCorner.LowerRight)]
    [InlineData("Dark", TrayCorner.UpperRight)]
    [InlineData("Light", TrayCorner.LowerRight)]
    [InlineData("Light", TrayCorner.UpperRight)]
    public void Usage(string theme, TrayCorner corner)
    {
        if (Folder is null)
            Assert.Skip("Draws on the real screen; set LUNAR_SHOTS.");
        RunOnSta(() =>
        {
            foreach (var usage in new[] { true, false })
            {
                using var stage = new Stage(200, 300, 700, 240);
                using var rig = new TrayRig(on: false);
                using var load = new Lunar.Desktop.Features.Tray.UsageViewModel(rig.Load, work => work());
                using var model = rig.NewModel();
                load.Resume();
                model.Resume();
                rig.Load.Tell(new(79, 7, 100));
                rig.Power.Tell(new(true, 62));
                Lunar.Desktop.Features.Tray.TrayPanelWindow window = usage ? new Lunar.Desktop.Features.Tray.UsageWindow { DataContext = load } : new Lunar.Desktop.Features.Tray.TrayWindow { DataContext = model };
                Shoot(stage, window, theme, () =>
                {
                    window.Attach(new GlassBackdrop(Without(window), window));
                    window.SetLook(60, solid: false);
                    window.SetCorner(corner);
                    var dpi = VisualTreeHelper.GetDpi(window);
                    window.MoveTo(new PixelRect((int)(320 * dpi.DpiScaleX), (int)(320 * dpi.DpiScaleY), 1, 1), window.Width);
                }, () => window.Glass.ShowsGlass, System.IO.Path.Combine(Folder!, $"{(usage ? "usage" : "icons")}-{corner}-{theme}.png"));
            }
        });
    }

    [Theory]
    [InlineData("Dark")]
    [InlineData("Light")]
    public void Flyouts(string theme)
    {
        if (Folder is null)
            Assert.Skip("Draws on the real screen; set LUNAR_SHOTS.");
        RunOnSta(() =>
        {
            using var rig = new TrayRig(on: false);
            using var model = rig.NewModel();
            model.Resume();
            rig.Power.Tell(new(true, 62));
            rig.Downloads.Tell(default);
            rig.Devices.Tell(new("Made-up buds", Lunar.Application.System.Models.DeviceKind.Headphones, 70), new("Made-up mouse", Lunar.Application.System.Models.DeviceKind.Mouse, null));
            rig.Networks.Found = [new("Made-up home", 90, true, true, true), new("Made-up cafe", 60, false, false, true), new("Made-up neighbour with a long name", 30, true, false, false)];
            foreach (var flyout in Enum.GetValues<Lunar.Desktop.Features.Tray.TrayFlyout>())
            {
                using var stage = new Stage(200, 200, 560, 620);
                if (flyout == Lunar.Desktop.Features.Tray.TrayFlyout.Wifi)
                    model.Networks.Open();
                var window = new Lunar.Desktop.Features.Tray.FlyoutWindow { DataContext = model };
                Shoot(stage, window, theme, () =>
                {
                    window.Attach(new GlassBackdrop(Without(window), window));
                    window.SetLook(60, solid: false);
                    window.SetContent(flyout, below: true);
                    var dpi = VisualTreeHelper.GetDpi(window);
                    window.MoveTo(new PixelRect((int)(300 * dpi.DpiScaleX), (int)(230 * dpi.DpiScaleY), 1, 1), window.Width);
                }, () => window.Glass.ShowsGlass, System.IO.Path.Combine(Folder!, $"flyout-{flyout}-{theme}.png"));
            }
        });
    }

    /// <summary>Shows the window over the stage, waits for its glass and takes a picture of both.</summary>
    internal static void Shoot(Stage stage, Window window, string theme, Action place, Func<bool> ready, string file)
    {
        foreach (var dictionary in new[] { $"Themes/Colors.{theme}", "Themes/Typography", "Themes/Spacing", "Themes/Components", "Controls/ControlStyles" })
            window.Resources.MergedDictionaries.Add(new ResourceDictionary { Source = new Uri($"/Lunar.Desktop;component/{dictionary}.xaml", UriKind.Relative) });
        window.Show();
        try
        {
            place();
            DockRig.Until(ready);
            Rest(900);
            // What is behind stays as it is; then the window itself may be in the picture for a moment.
            foreach (var pane in Panes(window))
                pane.Behind?.Pause();
            Rest(200);
            SetWindowDisplayAffinity(new WindowInteropHelper(window).Handle, 0);
            Rest(400);
            stage.Save(file);
        }
        finally
        {
            window.Close();
        }
    }

    /// <summary>What is behind this window, which has a handle already. The stage belongs to this process too, so the process cannot be left out.</summary>
    internal static ScreenBackdrop Without(Window window)
    {
        var own = new WindowInteropHelper(window).Handle;
        return new ScreenBackdrop(null, other => other == own);
    }

    internal static void Rest(int milliseconds)
    {
        var end = System.Environment.TickCount64 + milliseconds;
        while (System.Environment.TickCount64 < end)
        {
            DockRig.Pump();
            Thread.Sleep(10);
        }
    }

    private static IEnumerable<GlassPane> Panes(DependencyObject root)
    {
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
        {
            var child = VisualTreeHelper.GetChild(root, i);
            if (child is GlassPane pane)
                yield return pane;
            foreach (var inner in Panes(child))
                yield return inner;
        }
    }

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static extern bool SetWindowDisplayAffinity(nint window, uint affinity);

    /// <summary>A bright made-up picture with text, edges and dark parts, in units of the window.</summary>
    internal sealed class Stage : IDisposable
    {
        private readonly Window _window;

        /// <param name="plain">One colour instead of the picture.</param>
        public Stage(double left, double top, double width, double height, Brush? plain = null)
        {
            var canvas = new Canvas { Background = plain ?? new LinearGradientBrush(Color.FromRgb(20, 60, 160), Color.FromRgb(250, 180, 90), 0) };
            for (var i = 0; plain is null && i < 12; i++)
            {
                var circle = new Ellipse { Width = 90, Height = 90, Fill = new SolidColorBrush(i % 3 == 0 ? Colors.White : i % 3 == 1 ? Color.FromRgb(230, 40, 90) : Color.FromRgb(10, 20, 30)) };
                Canvas.SetLeft(circle, i * width / 12);
                Canvas.SetTop(circle, height - 130 + (i % 2 * 40));
                canvas.Children.Add(circle);
            }

            for (var i = 0; plain is null && i < 9; i++)
            {
                var text = new TextBlock { Text = "The quick brown fox jumps over the lazy dog. 0123456789  The quick brown fox jumps over the lazy dog.", FontSize = 15, Foreground = i % 2 == 0 ? Brushes.White : Brushes.Black };
                Canvas.SetTop(text, i * 22);
                canvas.Children.Add(text);
            }

            _window = new Window
            {
                WindowStyle = WindowStyle.None,
                ResizeMode = ResizeMode.NoResize,
                Topmost = true,
                ShowActivated = false,
                ShowInTaskbar = false,
                WindowStartupLocation = WindowStartupLocation.Manual,
                Left = left,
                Top = top,
                Width = width,
                Height = height,
                Content = canvas
            };
            _window.Show();
            Rest(300);
        }

        public void Save(string file)
        {
            var dpi = VisualTreeHelper.GetDpi(_window);
            var area = new PixelRect((int)(_window.Left * dpi.DpiScaleX), (int)(_window.Top * dpi.DpiScaleY), (int)(_window.Width * dpi.DpiScaleX), (int)(_window.Height * dpi.DpiScaleY));
            var full = Capture(area);
            Directory.CreateDirectory(System.IO.Path.GetDirectoryName(file)!);
            var encoder = new PngBitmapEncoder();
            encoder.Frames.Add(BitmapFrame.Create(BitmapSource.Create(area.Width, area.Height, 96, 96, PixelFormats.Bgr32, null, full, area.Width * 4)));
            using var stream = File.Create(file);
            encoder.Save(stream);
        }

        private static byte[] Capture(PixelRect area)
        {
            using var bitmap = new System.Drawing.Bitmap(area.Width, area.Height);
            using (var graphics = System.Drawing.Graphics.FromImage(bitmap))
                graphics.CopyFromScreen(area.X, area.Y, 0, 0, bitmap.Size);
            var bits = bitmap.LockBits(new System.Drawing.Rectangle(0, 0, area.Width, area.Height), System.Drawing.Imaging.ImageLockMode.ReadOnly, System.Drawing.Imaging.PixelFormat.Format32bppRgb);
            var pixels = new byte[area.Width * area.Height * 4];
            Marshal.Copy(bits.Scan0, pixels, 0, pixels.Length);
            bitmap.UnlockBits(bits);
            return pixels;
        }

        public void Dispose() => _window.Close();
    }
}
