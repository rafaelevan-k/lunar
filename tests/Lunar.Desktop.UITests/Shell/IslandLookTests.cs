using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Lunar.Application.Abstractions.Audio;
using Lunar.Application.Abstractions.Conversion;
using Lunar.Application.Abstractions.Diagnostics;
using Lunar.Application.Abstractions.Media;
using Lunar.Application.Abstractions.Notes;
using Lunar.Application.Abstractions.Settings;
using Lunar.Application.Abstractions.Shell;
using Lunar.Application.Abstractions.System;
using Lunar.Application.Abstractions.Usage;
using Lunar.Application.Conversion.UseCases;
using Lunar.Application.Focus;
using Lunar.Application.Media.Models;
using Lunar.Application.Media.UseCases;
using Lunar.Application.Notes;
using Lunar.Application.Recording;
using Lunar.Application.Settings;
using Lunar.Application.Settings.Models;
using Lunar.Application.Shell.Models;
using Lunar.Application.Tests.Fakes;
using Lunar.Application.Usage;
using Lunar.Desktop.Composition;
using Lunar.Desktop.Features.Converter;
using Lunar.Desktop.Features.Eyes;
using Lunar.Desktop.Features.MediaControls;
using Lunar.Desktop.Features.Notes;
using Lunar.Desktop.Features.Pomodoro;
using Lunar.Desktop.Features.Recorder;
using Lunar.Desktop.Features.SystemControls;
using Lunar.Desktop.Features.Translate;
using Lunar.Desktop.Features.Usage;
using Lunar.Desktop.Navigation;
using Lunar.Desktop.Shell;
using Lunar.Desktop.UITests.Features;
using Lunar.Desktop.UITests.Themes;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace Lunar.Desktop.UITests.Shell;

// FE-46 (ADR-0033): the island's look. The real window, shell, controllers and all six real pages, with working stand-ins for Windows. How it looks on a
// real screen over a light and a dark wallpaper is the owner's manual check.
public sealed class IslandLookTests
{
    private static ResourceDictionary Load(params string[] relative)
    {
        var path = System.IO.Path.Combine([ThemeTokenTests.DesktopDirectory, .. relative]);
        var text = File.ReadAllText(path).Replace("\"clr-namespace:Lunar.Desktop.Controls\"", "\"clr-namespace:Lunar.Desktop.Controls;assembly=Lunar.Desktop\"")
            .Replace("\"clr-namespace:Lunar.Desktop.Shell\"", "\"clr-namespace:Lunar.Desktop.Shell;assembly=Lunar.Desktop\"");
        return (ResourceDictionary)XamlReader.Parse(text);
    }

    private static void RunOnSta(Action action)
    {
        Exception? failure = null;
        var thread = new Thread(() =>
        {
            try
            {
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
            throw new InvalidOperationException("WPF island look check failed.", failure);
    }

    private static void Pump(Func<bool> done)
    {
        var end = DateTime.UtcNow.AddSeconds(10);
        while (!done() && DateTime.UtcNow < end)
        {
            Dispatcher.CurrentDispatcher.Invoke(DispatcherPriority.Background, new Action(() => { }));
            Thread.Sleep(2);
        }

        Assert.True(done(), "The island did not reach the expected state in time.");
    }

    private static void Wait(Task task)
    {
        Pump(() => task.IsCompleted);
        task.GetAwaiter().GetResult();
    }

    /// <summary>Artwork of one colour, as a player would send it.</summary>
    private static byte[] Artwork(Color color)
    {
        var pixels = new byte[32 * 32 * 4];
        for (var i = 0; i < pixels.Length; i += 4)
            (pixels[i], pixels[i + 1], pixels[i + 2], pixels[i + 3]) = (color.B, color.G, color.R, (byte)255);
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(BitmapSource.Create(32, 32, 96, 96, PixelFormats.Bgra32, null, pixels, 32 * 4)));
        using var stream = new MemoryStream();
        encoder.Save(stream);
        return stream.ToArray();
    }

    private static MediaSessionSnapshot Song(Color artwork, string title = "Midnight City") =>
        new("a", "Player", title, "M83", MediaPlaybackStatus.Playing, TimeSpan.FromSeconds(74), TimeSpan.FromSeconds(243),
            new MediaCapabilities(true, true, true, true), true, Artwork(artwork));

    private sealed class Rig : IDisposable
    {
        private readonly List<IDisposable> _owned = [];

        public Rig(string palette = "Colors.Dark.xaml")
        {
            var dispatcher = Dispatcher.CurrentDispatcher;
            SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext(dispatcher));
            Action<Action> post = work =>
            {
                if (dispatcher.CheckAccess())
                    work();
                else
                    dispatcher.BeginInvoke(work);
            };
            var launcher = new RecordsPageTests.FakeLauncher();
            var repository = new UsagePageViewModelTests.Settings();
            repository.Current = LunarSettings.Defaults with { Usage = new UsageSettings { Enabled = true } };
            var services = Own(ServiceRegistration.BuildServiceProvider(s =>
            {
                s.AddSingleton<ISettingsRepository>(repository);
                s.AddSingleton<IMediaService>(Media);
                s.AddSingleton<IRendererAvailability>(new StubRenderer(false));
                s.AddSingleton<IUsageSource>(new UsagePageViewModelTests.Source());
                s.AddSingleton<INotesRepository>(new FakeNotesRepository());
                s.AddSingleton<IFocusModeControl>(new PomodoroPageTests.FakeFocus());
                s.AddSingleton<IFocusSessionMarker>(new PomodoroPageTests.Marker());
                s.AddSingleton<IAudioInputCatalog>(new RecordsPageTests.FakeCatalog());
                s.AddSingleton<IVoiceCaptureEngine>(new RecordsPageTests.FakeEngine());
                s.AddSingleton<IRecordingFiles>(new RecordsPageTests.FakeFiles());
            }));
            var settings = services.GetRequiredService<SettingsService>();
            Wait(settings.LoadAsync(CancellationToken.None));

            Island = new IslandViewModel();
            Navigation = new PageNavigationViewModel(["System", "Media", "Pomodoro", "Converter", "Notes", "Usage"]);
            var brightnessService = new FakeBrightnessService();
            var brightness = Own(new BrightnessCardViewModel(brightnessService, Own(new Lunar.Application.System.UseCases.BrightnessWriter(brightnessService)),
                () => null, launcher, post, new ManualTimer()));
            var system = Own(new SystemPageViewModel(new FakeVolumeService(), new FakeWifiService(), new FakeBluetoothService(), services.GetRequiredService<ILocaleClock>(), launcher, post)
            {
                Brightness = brightness
            });
            var media = Own(new MediaPageViewModel(services.GetRequiredService<MediaSessionTracker>(), services.GetRequiredService<MediaTransport>(),
                services.GetRequiredService<SeekMedia>(), post));
            FocusService = services.GetRequiredService<PomodoroService>();
            Focus = Own(new PomodoroPageViewModel(FocusService, launcher, post));
            var queue = Own(new ConverterQueueViewModel(services.GetRequiredService<StartConversion>(), services.GetRequiredService<IConversionQueue>(), new RecordingRevealer(), post, null));
            var converter = Own(new ConverterPageViewModel(services.GetRequiredService<IConversionPlanner>(), services.GetRequiredService<IRendererAvailability>(),
                services.GetRequiredService<IFilePicker>(), services.GetRequiredService<IFolderPicker>(), queue, post, null));
            var notes = Own(new NotesPageViewModel(services.GetRequiredService<NotesService>(), post, new DispatcherOneShotTimer(), new DispatcherOneShotTimer()));
            Recording = services.GetRequiredService<RecordingService>();
            Records = Own(new RecordsViewModel(Recording, new RecordsPageTests.FakeFolders(), new RecordsPageTests.FakeRevealer(), launcher, post, TimeProvider.System));
            var usage = Own(new UsagePageViewModel(services.GetRequiredService<UsageMonitor>(), settings, post, null));

            Pages =
            [
                new SystemPage { DataContext = system },
                new MediaPage { DataContext = media },
                new PomodoroPage { DataContext = Focus },
                new ConverterPage { DataContext = converter },
                new NotesHostPage { DataContext = new NotesHostViewModel(notes, Records) },
                new UsagePage { DataContext = usage }
            ];
            var swiper = new SwiperView();
            swiper.Initialize(Navigation, Pages, true);
            Shell = Own(new IslandShellView(new EyesView(), swiper, Island, true));
            Window = new IslandWindow { DataContext = Island, ViewContent = Shell, ShowActivated = false };
            Window.SetResourceReference(Control.ForegroundProperty, "Lunar.Brush.TextPrimary"); // the app gets this from its own resources; a theme on the window does not reach it

            // The window's own resources stand in for the application's; the island's palette is added over them, as in the app.
            foreach (var dictionary in new[] { palette, "Typography.xaml", "Spacing.xaml", "Components.xaml" })
                Window.Resources.MergedDictionaries.Add(Load("Themes", dictionary));
            Window.Resources.MergedDictionaries.Add(Load("Controls", "ControlStyles.xaml"));
            Window.IslandPalette = () => [Load("Themes", "Colors.Dark.xaml"), Load("Themes", "Colors.Island.xaml"), Load("Themes", "Components.xaml")];

            MediaPill = Own(new MediaPillViewModel(media, Meter, settings, Timer, post));
            MediaView = new MediaPillView { DataContext = MediaPill };
            RecordingView = new RecordingPillView { DataContext = Records };
            _ = new WindowInteropHelper(Window).EnsureHandle();
            var dpi = (int)Math.Round(VisualTreeHelper.GetDpi(Window).DpiScaleX * 96);
            var display = new DisplayInfo("DISPLAY1", true, new PixelRect(0, 0, 1920, 1080), new PixelRect(0, 0, 1920, 1020), dpi, dpi);
            Position = Own(new IslandPositionController(Window, Island, new OneDisplay(display), new NoLog(), new IslandSettings { TopOffsetDip = 100 }));
            Own(new IslandTransitionController(Window, Island, true));
            Activity = Own(new IslandActivityController(Island, Shell, Records, RecordingView, Focus, new FocusPillView { DataContext = Focus }, MediaPill, MediaView));
            IslandStyleApplier.Apply(IslandStyle.Pill, Island, Shell, Window, Position, place: false); // as App does before the first show
            Activity.AttachWindow(Window);
            Position.Start();
            Window.Show();
            Wait(Task.WhenAll(system.InitializeAsync(), brightness.InitializeAsync(), media.InitializeAsync(), usage.InitializeAsync(CancellationToken.None),
                notes.InitializeAsync(), Records.RefreshInputsAsync(CancellationToken.None)));
            Settle();
            PillBorder = Assert.IsType<Border>(Window.Content);
        }

        public FakeMediaService Media { get; } = new();

        public MediaPillTests.FakeMeter Meter { get; } = new();

        public MediaPillTests.FakeTimer Timer { get; } = new();

        public IReadOnlyList<FrameworkElement> Pages { get; }

        public PageNavigationViewModel Navigation { get; }

        public IslandViewModel Island { get; }

        public IslandShellView Shell { get; }

        public IslandWindow Window { get; }

        public Border PillBorder { get; }

        public IslandPositionController Position { get; }

        public IslandActivityController Activity { get; }

        public MediaPillViewModel MediaPill { get; }

        public MediaPillView MediaView { get; }

        public RecordingPillView RecordingView { get; }

        public RecordsViewModel Records { get; }

        public RecordingService Recording { get; }

        public PomodoroPageViewModel Focus { get; }

        public PomodoroService FocusService { get; }

        private T Own<T>(T item)
            where T : IDisposable
        {
            _owned.Add(item);
            return item;
        }

        public void Settle()
        {
            Dispatcher.CurrentDispatcher.Invoke(DispatcherPriority.ContextIdle, new Action(() => { }));
            Window.UpdateLayout();
        }

        public void UseStyle(IslandStyle style)
        {
            IslandStyleApplier.Apply(style, Island, Shell, Window, Position);
            Settle();
        }

        public void Play(params MediaSessionSnapshot[] sessions)
        {
            Media.SetSessions(sessions);
            Pump(() => MediaPill.HasArtwork == sessions.Any(s => s.Artwork is { Length: > 0 }));
            Settle();
        }

        public void Record(bool on)
        {
            Wait(on ? Recording.StartAsync(CancellationToken.None) : Recording.StopAsync());
            Pump(() => Records.ShowsInIsland == on);
            Settle();
        }

        public void RunFocus(bool on)
        {
            Wait(on ? FocusService.StartAsync(25, CancellationToken.None) : FocusService.StopAsync());
            Pump(() => Focus.IsActive == on);
            Settle();
        }

        public void Open(bool open)
        {
            Island.Toggle();
            Pump(() => Island.State == (open ? IslandVisualState.Expanded : IslandVisualState.Idle));
            Settle();
        }

        public void Dispose()
        {
            for (var i = _owned.Count - 1; i >= 0; i--)
                _owned[i].Dispose();
            Window.Close();
        }
    }

    private sealed class OneDisplay(DisplayInfo display) : IWindowEnvironment
    {
        public event Action? DisplaysChanged
        {
            add { }
            remove { }
        }

        public Lunar.Domain.Shared.Result Start() => Lunar.Domain.Shared.Result.Success();

        public Lunar.Domain.Shared.Result<IReadOnlyList<DisplayInfo>> GetDisplays() => Lunar.Domain.Shared.Result.Success<IReadOnlyList<DisplayInfo>>([display]);

        public void Dispose()
        {
        }
    }

    private sealed class NoLog : IDiagnosticLog
    {
        public void Write(DiagnosticEvent diagnosticEvent)
        {
        }
    }

    private static Color Line(Rig rig) => Assert.IsType<SolidColorBrush>(rig.PillBorder.BorderBrush).Color;

    // ---- colours ------------------------------------------------------------------------------------------------------

    [Fact]
    public void TheIslandIsBlackInBothStylesWhateverTheTheme() => RunOnSta(() =>
    {
        using var rig = new Rig("Colors.Light.xaml");
        foreach (var style in new[] { IslandStyle.Pill, IslandStyle.Notch, IslandStyle.Pill })
        {
            rig.UseStyle(style);
            Assert.Equal(Colors.Black, Assert.IsType<SolidColorBrush>(rig.PillBorder.Background).Color);
            Assert.Equal((Color)ColorConverter.ConvertFromString("#F6F7FB"), ((SolidColorBrush)rig.Pages[0].FindResource("Lunar.Brush.TextPrimary")).Color);
        }

        // As in High Contrast: without its own palette the island takes the application's colours and outline, also while it is open.
        rig.Open(true);
        rig.Window.IslandPalette = null;
        rig.Window.ApplyPalette();
        Assert.Equal((Color)ColorConverter.ConvertFromString("#F6F7FB"), ((SolidColorBrush)rig.PillBorder.Background).Color);
        Assert.Same(rig.Window.FindResource("Lunar.Brush.Border"), rig.PillBorder.BorderBrush);
    });

    [Fact]
    public void TheLineIsFaintAtRestTakesTheActivitysColourAndIsAlwaysOpaque()
    {
        var red = Color.FromRgb(255, 69, 58);
        var white = Color.FromRgb(246, 247, 251);
        var blue = Color.FromRgb(40, 90, 220);
        var rest = IslandLine.For(IslandActivity.Eyes, red, white, blue);
        Assert.Equal(rest.R, rest.G);
        Assert.Equal(rest.G, rest.B);
        Assert.InRange(rest.R, 20, 60); // seen on black, but only just
        Assert.Equal(rest, IslandLine.For(IslandActivity.Translating, red, white, blue));
        Assert.Equal(rest, IslandLine.For(IslandActivity.MediaPlaying, red, white, null)); // a grey picture has no colour to take
        Assert.Equal(Color.FromRgb(128, 34, 29), IslandLine.For(IslandActivity.Recording, red, white, blue));
        Assert.Equal(Color.FromRgb(20, 45, 110), IslandLine.For(IslandActivity.MediaPlaying, red, white, blue));
        Assert.All(Enum.GetValues<IslandActivity>(), a => Assert.Equal(255, IslandLine.For(a, red, white, blue).A));
    }

    [Fact]
    public void TheLineFollowsWhatRunsAndGoesBack() => RunOnSta(() =>
    {
        using var rig = new Rig();
        var rest = Line(rig);

        rig.Play(Song(Color.FromRgb(200, 60, 120)));
        Assert.Equal(IslandActivity.MediaPlaying, rig.Activity.Current);
        Assert.Equal(Color.FromRgb(100, 30, 60), Line(rig));
        rig.Play(Song(Color.FromRgb(40, 160, 80), "Another")); // the next track has another picture
        Pump(() => Line(rig) == Color.FromRgb(20, 80, 40));

        rig.Record(true);
        var recording = Line(rig);
        Assert.True(recording.R > 2 * recording.G && recording.R > 2 * recording.B, $"recording draws {recording}");
        rig.UseStyle(IslandStyle.Notch);
        Assert.Equal(new Thickness(0), rig.PillBorder.BorderThickness); // the Notch has no line; it is part of the screen's edge
        rig.UseStyle(IslandStyle.Pill);
        Assert.Equal(recording, Line(rig));
        rig.Open(true);
        Assert.Equal(new Thickness(1), rig.PillBorder.BorderThickness);
        rig.Open(false);

        rig.Record(false);
        rig.Play();
        rig.Timer.Fire();
        rig.Settle();
        Assert.Equal(IslandActivity.Eyes, rig.Activity.Current);
        Assert.Equal(rest, Line(rig));
    });

    // ---- sizes --------------------------------------------------------------------------------------------------------

    [Fact]
    public void PauseAndStopKeepTheirTargetInBothStyles() => RunOnSta(() =>
    {
        using var rig = new Rig();
        rig.Record(true);
        foreach (var style in new[] { IslandStyle.Pill, IslandStyle.Notch })
        {
            rig.UseStyle(style);
            foreach (var name in new[] { "PauseButton", "StopButton" })
            {
                var button = (FrameworkElement)rig.RecordingView.FindName(name);
                Assert.True(button.ActualWidth >= 24 && button.ActualHeight >= 24, $"{style}: {name} is {button.ActualWidth}x{button.ActualHeight}");
                var top = button.TranslatePoint(new Point(0, 0), rig.PillBorder).Y;
                Assert.True(top >= 0 && top + button.ActualHeight <= IslandLayout.IdleHeightFor(style), $"{style}: {name} leaves the pill");
            }
        }
    });

    // ---- soft buttons -------------------------------------------------------------------------------------------------

    [Fact]
    public void TheMediaAndPomodoroButtonsAreSoftFillsWithAFocusRing() => RunOnSta(() =>
    {
        using var rig = new Rig();
        rig.Play(Song(Color.FromRgb(200, 60, 120)));
        rig.Open(true);
        foreach (var (page, names) in new[] { (1, new[] { "PreviousButton", "NextButton" }), (2, new[] { "LessButton", "MoreButton", "StartButton" }) })
        {
            rig.Navigation.GoTo(page);
            rig.Settle();
            foreach (var name in names)
            {
                var button = (Button)rig.Pages[page].FindName(name);
                var face = (Border)button.Template.FindName("Face", button);
                Assert.Same(rig.Pages[page].FindResource("Lunar.Brush.Control"), face.Background);
                Assert.Equal(new Thickness(0), face.BorderThickness);
                Assert.Same(rig.Window.FindResource("Lunar.Style.FocusVisual"), button.FocusVisualStyle);
                Assert.Contains(button.Template.Triggers.OfType<DataTrigger>(), t => // the outline comes back in High Contrast
                    ((System.Windows.Data.Binding)t.Binding).Path.PathParameters.OfType<System.Reflection.PropertyInfo>().Any(p => p.Name == nameof(SystemParameters.HighContrast)));
            }
        }
    });

    // ---- pictures for the owner ---------------------------------------------------------------------------------------

    [Fact]
    public void RendersEveryCollapsedStateAndEveryPageForReview()
    {
        var dir = System.Environment.GetEnvironmentVariable("LUNAR_RENDER_DIR");
        if (string.IsNullOrEmpty(dir))
            Assert.Skip("Renders PNGs for a person to look at; set LUNAR_RENDER_DIR to a folder to run it.");
        RunOnSta(() =>
        {
            foreach (var style in new[] { IslandStyle.Pill, IslandStyle.Notch })
                Render(dir, style);
        });
    }

    private static void Render(string dir, IslandStyle style)
    {
        using var rig = new Rig();
        rig.UseStyle(style);
        void Shot(string name)
        {
            var until = DateTime.UtcNow.AddMilliseconds(400);
            Pump(() => DateTime.UtcNow > until);
            rig.Settle();
            var width = rig.Window.ActualWidth;
            var height = rig.Window.ActualHeight;

            // A light and a dark wallpaper side by side, so the outline can be judged on both.
            var wallpaper = new DrawingVisual();
            using (var context = wallpaper.RenderOpen())
            {
                context.DrawRectangle(Brushes.LightSteelBlue, null, new Rect(0, 0, width / 2, height + 8));
                context.DrawRectangle(new SolidColorBrush(Color.FromRgb(0x14, 0x16, 0x1C)), null, new Rect(width / 2, 0, width / 2, height + 8));
            }

            var bitmap = new RenderTargetBitmap((int)Math.Ceiling(width * 2), (int)Math.Ceiling((height + 8) * 2), 192, 192, PixelFormats.Pbgra32);
            bitmap.Render(wallpaper);
            bitmap.Render(rig.PillBorder);
            var encoder = new PngBitmapEncoder();
            encoder.Frames.Add(BitmapFrame.Create(bitmap));
            using var file = File.Create(System.IO.Path.Combine(dir, $"{style.ToString().ToLowerInvariant()}-{name}.png"));
            encoder.Save(file);
        }

        Shot("1-eyes");
        rig.Play(Song(Color.FromRgb(200, 60, 120)));
        rig.Meter.Emit([0.9f, 0.6f, 0.8f, 0.4f, 0.7f, 0.3f]);
        Shot("2-media");
        rig.RunFocus(true);
        Shot("3-focus");
        rig.Record(true);
        Shot("4-recording");
        rig.Record(false);
        rig.RunFocus(false);
        rig.Play();
        Pump(() => rig.Timer.Pending is not null || !rig.MediaPill.ShowsInIsland);
        rig.Timer.Fire();
        rig.Shell.SetIdleActivity(new TranslatingPillView(new RelayCommand(() => { })));
        Shot("5-translating");
        rig.Play(Song(Color.FromRgb(200, 60, 120)));
        rig.Open(true);
        for (var page = 0; page < rig.Pages.Count; page++)
        {
            rig.Navigation.GoTo(page);
            Shot("page-" + (page + 1) + "-" + rig.Navigation.Titles[page].ToLowerInvariant());
        }

        rig.Navigation.GoTo(2);
        rig.RunFocus(true);
        Shot("page-3b-pomodoro-running");
        rig.RunFocus(false);
    }
}
