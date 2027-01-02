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
using Lunar.Desktop.Features.Cards;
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

    internal static void RunOnSta(Action action)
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
        {
            // A test that skips itself is skipped, not failed: xunit only sees that when its own exception arrives unwrapped.
            if (failure.Message.StartsWith("$XunitDynamicSkip$", StringComparison.Ordinal))
                System.Runtime.ExceptionServices.ExceptionDispatchInfo.Throw(failure);
            throw new InvalidOperationException("WPF island look check failed.", failure);
        }
    }

    internal static void Pump(Func<bool> done)
    {
        var end = DateTime.UtcNow.AddSeconds(10);
        while (!done() && DateTime.UtcNow < end)
        {
            Dispatcher.CurrentDispatcher.Invoke(DispatcherPriority.Background, new Action(() => { }));
            Thread.Sleep(2);
        }

        Assert.True(done(), "The island did not reach the expected state in time.");
    }

    internal static void Wait(Task task)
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

    internal static MediaSessionSnapshot Song(Color artwork, string title = "Midnight City") =>
        new("a", "Player", title, "M83", MediaPlaybackStatus.Playing, TimeSpan.FromSeconds(74), TimeSpan.FromSeconds(243),
            new MediaCapabilities(true, true, true, true), true, Artwork(artwork));

    internal sealed class Rig : IDisposable
    {
        private readonly List<IDisposable> _owned = [];

        public Rig(string palette = "Colors.Dark.xaml", bool reduceMotion = true, Lunar.Application.Abstractions.Shell.IScreenBackdrop? backdrop = null)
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
            var brightnessService = Brightness = new FakeBrightnessService();
            Settings = settings;
            Post = post;
            var brightness = Own(new BrightnessCardViewModel(brightnessService, Own(new Lunar.Application.System.UseCases.BrightnessWriter(brightnessService)),
                () => null, launcher, post, new ManualTimer()));
            var system = Own(new SystemPageViewModel(Volume, new FakeWifiService(), new FakeBluetoothService(), services.GetRequiredService<ILocaleClock>(), launcher, post)
            {
                Brightness = brightness
            });
            var media = Own(new MediaPageViewModel(services.GetRequiredService<MediaSessionTracker>(), services.GetRequiredService<MediaTransport>(),
                services.GetRequiredService<SeekMedia>(), post));
            FocusService = services.GetRequiredService<PomodoroService>();
            Focus = Own(new PomodoroPageViewModel(FocusService, launcher, post));
            var queue = Conversions = Own(new ConverterQueueViewModel(services.GetRequiredService<StartConversion>(), services.GetRequiredService<IConversionQueue>(), new RecordingRevealer(), post, null));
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
            swiper.Initialize(Navigation, Pages, reduceMotion);
            Shell = Own(new IslandShellView(new EyesView(), swiper, Island, reduceMotion));
            Window = new IslandWindow { DataContext = Island, ViewContent = Shell, ShowActivated = false, Backdrop = backdrop };
            Window.SetResourceReference(Control.ForegroundProperty, "Lunar.Brush.TextPrimary"); // the app gets this from its own resources; a theme on the window does not reach it

            // The window's own resources stand in for the application's; the island's palette is added over them, as in the app.
            foreach (var dictionary in new[] { palette, "Typography.xaml", "Spacing.xaml", "Components.xaml" })
                Window.Resources.MergedDictionaries.Add(Load("Themes", dictionary));
            Window.Resources.MergedDictionaries.Add(Load("Controls", "ControlStyles.xaml"));
            Window.IslandPalette = () => [Load("Themes", "Colors.Dark.xaml"), Load("Themes", "Colors.Island.xaml"), Load("Themes", "Components.xaml")];

            MediaPill = Own(new MediaPillViewModel(media, Meter, settings, Timer, post));
            MediaView = new MediaPillView { DataContext = MediaPill };
            RecordingView = new RecordingPillView { DataContext = Records };
            MediaPage = media;
            NotesHost = (NotesHostViewModel)Pages[(int)IslandPage.Notes].DataContext;
            var allPages = new RelayCommand(() => Island.ShowPages());
            Cards = new Dictionary<IslandActivity, FrameworkElement>
            {
                [IslandActivity.MediaPlaying] = new MediaCard { DataContext = media, AllPagesCommand = allPages },
                [IslandActivity.FocusCountdown] = new FocusCard { DataContext = Focus, AllPagesCommand = allPages },
                [IslandActivity.Recording] = new RecordingCard { DataContext = Records, AllPagesCommand = allPages }
            };
            Shell.SetCards(Cards);
            var closer = Own(new ActivityCards(Island, Records, Focus, media));
            Clicks = new ActivityPages(Island, Navigation, NotesHost, activity => CardsOn && closer.CanShow(activity));
            _ = new WindowInteropHelper(Window).EnsureHandle();
            var dpi = (int)Math.Round(VisualTreeHelper.GetDpi(Window).DpiScaleX * 96);
            var display = new DisplayInfo("DISPLAY1", true, new PixelRect(0, 0, 1920, 1080), new PixelRect(0, 0, 1920, 1020), dpi, dpi);
            Position = Own(new IslandPositionController(Window, Island, new OneDisplay(display), new NoLog(), new IslandSettings { TopOffsetDip = 100 }));
            Own(new IslandTransitionController(Window, Island, reduceMotion));
            Activity = Own(new IslandActivityController(Island, Shell, Records, RecordingView, Focus, new FocusPillView { DataContext = Focus }, MediaPill, MediaView));
            IslandStyleApplier.Apply(IslandStyle.Pill, Island, Shell, Window, Position, place: false); // as App does before the first show
            Activity.AttachWindow(Window);
            SecondCircle = new SecondActivityView(MediaPill, Focus);
            Activity.AttachSecond(SecondCircle, Clicks.Open);
            Position.Start();
            Window.Show();
            Wait(Task.WhenAll(system.InitializeAsync(), brightness.InitializeAsync(), media.InitializeAsync(), usage.InitializeAsync(CancellationToken.None),
                notes.InitializeAsync(), Records.RefreshInputsAsync(CancellationToken.None)));
            Settle();
            PillBorder = Assert.IsType<Border>(Window.FindName("Pill"));
        }

        public FakeMediaService Media { get; } = new();

        public FakeVolumeService Volume { get; } = new();

        public FakeBrightnessService Brightness { get; }

        public ConverterQueueViewModel Conversions { get; }

        public SettingsService Settings { get; }

        public Action<Action> Post { get; }

        public MediaPageViewModel MediaPage { get; }

        public ConverterPageViewModel Converter => (ConverterPageViewModel)Pages[(int)IslandPage.Converter].DataContext;

        public NotesHostViewModel NotesHost { get; }

        /// <summary>The setting island.activityCard.</summary>
        public bool CardsOn { get; set; } = true;

        public IReadOnlyDictionary<IslandActivity, FrameworkElement> Cards { get; }

        public ActivityPages Clicks { get; }

        public SecondActivityView SecondCircle { get; }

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

        /// <summary>Lets the closed pill finish getting wider or narrower.</summary>
        public void Rest()
        {
            while (Window.IsMoving)
                Window.Advance(1.0 / 120);
            Settle();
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

    // ---- movement (ADR-0035) ------------------------------------------------------------------------------------------

    [Fact]
    public void WhileTheIslandMovesThePageIsAPictureThatGrowsWithTheOutline() => RunOnSta(() =>
    {
        using var rig = new Rig(reduceMotion: false);
        var swiper = rig.Shell.Swiper;
        var scale = (ScaleTransform)swiper.RenderTransform;

        rig.Island.Toggle();

        Assert.IsType<BitmapCache>(swiper.CacheMode);
        Assert.Equal(0, swiper.Opacity); // nothing of the page at the closed pill
        Assert.InRange(scale.ScaleX, 0.3, 0.5);
        var before = (Opacity: 0d, Scale: 0d);
        while (rig.Island.State == IslandVisualState.Expanding)
        {
            rig.Window.Advance(1.0 / 120);
            Assert.True(swiper.Opacity >= before.Opacity && scale.ScaleX >= before.Scale);
            before = (swiper.Opacity, scale.ScaleX);
        }

        Assert.InRange(swiper.Opacity, 0.98, 1);
        while (rig.Window.IsMoving)
            rig.Window.Advance(1.0 / 120);
        Assert.Null(swiper.CacheMode); // live and sharp again
        Assert.Equal((1d, 1d, 1d), (swiper.Opacity, scale.ScaleX, scale.ScaleY));

        rig.Island.Toggle();
        Assert.IsType<BitmapCache>(swiper.CacheMode);
        while (rig.Window.IsMoving)
            rig.Window.Advance(1.0 / 120);
        Assert.Equal(Visibility.Hidden, swiper.Visibility);
        Assert.Null(swiper.CacheMode);
        Assert.Equal(0, swiper.Opacity);
    });

    // ---- elements that travel (ADR-0035 §9) -----------------------------------------------------------------------------

    // Every pixel in the picture's colour, as one rectangle and how much of it is filled. Two copies would fill only a part of it.
    internal static (Int32Rect Box, double Filled) Find(Rig rig, Color color)
    {
        rig.Window.UpdateLayout();
        var (w, h) = ((int)rig.Window.PanelSize.Width + 16, (int)rig.Window.PanelSize.Height + 8);
        var shot = new RenderTargetBitmap(w, h, 96, 96, PixelFormats.Pbgra32);
        shot.Render(rig.PillBorder);
        var pixels = new byte[w * h * 4];
        shot.CopyPixels(pixels, w * 4, 0);
        var (left, top, right, bottom, count) = (w, h, -1, -1, 0);
        for (var i = 0; i < w * h; i++)
        {
            if (Math.Abs(pixels[i * 4] - color.B) > 3 || Math.Abs(pixels[(i * 4) + 1] - color.G) > 3 || Math.Abs(pixels[(i * 4) + 2] - color.R) > 3)
                continue;
            count++;
            (left, right, top, bottom) = (Math.Min(left, i % w), Math.Max(right, i % w), Math.Min(top, i / w), Math.Max(bottom, i / w));
        }

        return count == 0 ? (default, 0) : (new Int32Rect(left, top, right - left + 1, bottom - top + 1), (double)count / ((right - left + 1) * (bottom - top + 1)));
    }

    [Theory]
    [InlineData(IslandStyle.Pill)]
    [InlineData(IslandStyle.Notch)]
    public void ThePictureTravelsAndIsSeenExactlyOnceInEveryFrame(IslandStyle style) => RunOnSta(() =>
    {
        var color = Color.FromRgb(60, 20, 110); // dark, so the lifted colour of the bars is another one
        using var rig = new Rig(reduceMotion: false);
        rig.UseStyle(style);
        rig.Play(Song(color));
        rig.Navigation.GoTo((int)IslandPage.Media);
        rig.Rest();
        var thumbnail = (FrameworkElement)rig.MediaView.FindName("Thumbnail");
        var frame = (FrameworkElement)rig.Pages[(int)IslandPage.Media].FindName("ArtworkFrame");

        void Check(bool growing, Func<bool> running)
        {
            var before = Find(rig, color).Box;
            Assert.True(rig.Shell.Travel.IsTravelling);
            while (running())
            {
                rig.Window.Advance(1.0 / 60);
                var (box, filled) = Find(rig, color);
                Assert.InRange(filled, 0.85, 1); // one rounded square, whole: its corners and soft edges take up to 12 % when it is small
                Assert.InRange(Math.Abs(box.Width - box.Height), 0, 2);
                Assert.True(growing ? box.Width >= before.Width - 1 && box.Y >= before.Y - 1 : box.Width <= before.Width + 1 && box.Y <= before.Y + 1, $"{before} then {box}");
                before = box;
            }
        }

        var closed = Find(rig, color).Box;
        rig.Island.Toggle();
        Check(true, () => rig.Island.State == IslandVisualState.Expanding);
        Assert.False(rig.Shell.Travel.IsTravelling); // the page's own picture from the moment it can be used
        Assert.Equal((1d, 1d), (thumbnail.Opacity, frame.Opacity));
        var arrived = Find(rig, color).Box;
        while (rig.Window.IsMoving)
            rig.Window.Advance(1.0 / 60);
        rig.Settle();
        var open = Find(rig, color).Box;
        Assert.InRange(Math.Abs(arrived.X - open.X) + Math.Abs(arrived.Y - open.Y), 0, 6);
        Assert.InRange(open.Width, 71, 73);

        rig.Island.Toggle();
        Check(false, () => rig.Island.State == IslandVisualState.Collapsing);
        rig.Settle();
        Assert.Equal(closed, Find(rig, color).Box);
        Assert.Equal((1d, 1d), (thumbnail.Opacity, frame.Opacity));
    });

    [Fact]
    public void TurningAroundHalfWayKeepsTheTravellerWhereItIsAndLeavesNothingBehind() => RunOnSta(() =>
    {
        using var rig = new Rig(reduceMotion: false);
        rig.Play(Song(Color.FromRgb(60, 20, 110)));
        rig.Navigation.GoTo((int)IslandPage.Media);
        rig.Rest();
        for (var steps = 1; steps < 20; steps += 3)
        {
            rig.Island.Toggle();
            for (var i = 0; i < steps && rig.Island.State == IslandVisualState.Expanding; i++)
                rig.Window.Advance(1.0 / 120);
            Assert.Equal(IslandVisualState.Expanding, rig.Island.State);
            var before = rig.Shell.Travel.Place;
            rig.Island.Toggle();
            var after = rig.Shell.Travel.Place;
            Assert.InRange((after.TopLeft - before.TopLeft).Length + Math.Abs(after.Width - before.Width), 0, 0.5);
            while (rig.Window.IsMoving)
                rig.Window.Advance(1.0 / 120);
            Assert.False(rig.Shell.Travel.IsTravelling);
            Assert.Equal(1, ((FrameworkElement)rig.MediaView.FindName("Thumbnail")).Opacity);
            Assert.Equal(1, ((FrameworkElement)rig.Pages[(int)IslandPage.Media].FindName("ArtworkFrame")).Opacity);
        }
    });

    [Fact]
    public void TheFocusTimeTravelsToItsPage() => RunOnSta(() =>
    {
        using var rig = new Rig(reduceMotion: false);
        rig.RunFocus(true);
        rig.Navigation.GoTo((int)IslandPage.Pomodoro);
        rig.Rest();
        var time = (FrameworkElement)rig.Pages[(int)IslandPage.Pomodoro].FindName("TimeText");

        rig.Island.Toggle();
        Assert.True(rig.Shell.Travel.IsTravelling);
        Assert.Equal(0, time.Opacity);
        var eyes = rig.Shell.Children.OfType<EyesView>().Single();
        Assert.Equal((Visibility.Visible, 0d), (eyes.Visibility, eyes.Opacity)); // not on top of the time that is still there
        var before = rig.Shell.Travel.Place;
        while (rig.Island.State == IslandVisualState.Expanding)
        {
            rig.Window.Advance(1.0 / 120);
            if (!rig.Shell.Travel.IsTravelling)
                break;
            Assert.False(VisualTreeHelper.GetDrawing((Visual)VisualTreeHelper.GetChild(rig.Shell.Travel, 0)).Bounds.IsEmpty); // digits are drawn
            Assert.True(rig.Shell.Travel.Place.Height >= before.Height && rig.Shell.Travel.Place.Y >= before.Y);
            before = rig.Shell.Travel.Place;
        }

        Assert.Equal(1, time.Opacity);
        rig.Rest();
        Assert.Equal(1, eyes.Opacity);
    });

    [Fact]
    public void NothingTravelsToAPageWithoutTheElementOrWithoutAPictureOrWithReducedMotion() => RunOnSta(() =>
    {
        using (var rig = new Rig(reduceMotion: false))
        {
            rig.Play(Song(Color.FromRgb(60, 20, 110)));
            rig.Navigation.GoTo((int)IslandPage.System); // shows no picture
            rig.Island.Toggle();
            Assert.False(rig.Shell.Travel.IsTravelling);
            Assert.Equal(1, ((FrameworkElement)rig.MediaView.FindName("Thumbnail")).Opacity);
        }

        using (var rig = new Rig(reduceMotion: false))
        {
            rig.Play(new MediaSessionSnapshot("a", "Player", "Midnight City", "M83", MediaPlaybackStatus.Playing, TimeSpan.FromSeconds(74), TimeSpan.FromSeconds(243),
                new MediaCapabilities(true, true, true, true), true, null));
            rig.Navigation.GoTo((int)IslandPage.Media);
            rig.Island.Toggle();
            Assert.False(rig.Shell.Travel.IsTravelling);
        }

        using (var rig = new Rig())
        {
            rig.Play(Song(Color.FromRgb(60, 20, 110)));
            rig.Navigation.GoTo((int)IslandPage.Media);
            rig.Island.Toggle();
            Assert.False(rig.Shell.Travel.IsTravelling);
        }
    });

    /// <summary>Opt-in: how the real pages move on this PC, against the pass mark of ADR-0034, and a strip of pictures of it.</summary>
    [Fact]
    public void MeasuresTheMovementOfTheRealPages() => MeasureMovement(glass: false);

    /// <summary>The same with live glass behind the island (FE-78).</summary>
    [Fact]
    public void MeasuresTheMovementOfTheRealPagesOnGlass() => MeasureMovement(glass: true);

    private static void MeasureMovement(bool glass)
    {
        var dir = System.Environment.GetEnvironmentVariable("LUNAR_MEASURE_DIR");
        if (string.IsNullOrEmpty(dir))
            Assert.Skip("Measures frame times for a few minutes; set LUNAR_MEASURE_DIR to a folder to run it.");
        RunOnSta(() =>
        {
            using var file = new StreamWriter(System.IO.Path.Combine(dir, glass ? "pages-glass.csv" : "pages.csv"));
            file.WriteLine("outline;page;direction;frames;p95Ms;maxMs;within20Percent;over50;verdict");
            foreach (var style in new[] { IslandStyle.Pill, IslandStyle.Notch })
            {
                nint own = 0;
                using var rig = new Rig(reduceMotion: false, backdrop: glass ? new Lunar.Windows.Capture.ScreenBackdrop(null, other => other == own) : null);
                own = new WindowInteropHelper(rig.Window).Handle;
                rig.UseStyle(style);
                if (glass)
                {
                    Lunar.Desktop.UITests.Glass.GlassOnScreenTests.SetWindowDisplayAffinity(new WindowInteropHelper(rig.Window).Handle, 0x11); // as in the app: it must not see itself
                    rig.Window.SetSurface(glass: true, 60);
                    Pump(() => rig.Window.ShowsGlass);
                }

                rig.Play(Song(Color.FromRgb(200, 60, 120)));
                for (var page = 0; page < rig.Pages.Count; page++)
                {
                    rig.Navigation.GoTo(page);
                    Move(rig); // once, unmeasured: everything is loaded
                    Move(rig);
                    List<double> opening = [];
                    List<double> closing = [];
                    for (var i = 0; i < 20; i++)
                    {
                        opening.AddRange(Move(rig));
                        closing.AddRange(Move(rig));
                    }

                    foreach (var (direction, frames) in new[] { ("open", opening), ("close", closing) })
                    {
                        var sorted = frames.Order().ToList();
                        var within = 100.0 * sorted.Count(f => f <= 20) / sorted.Count;
                        var over = sorted.Count(f => f > 50);
                        file.WriteLine(string.Create(System.Globalization.CultureInfo.InvariantCulture,
                            $"{style};{rig.Navigation.Titles[page]};{direction};{sorted.Count};{sorted[(int)(0.95 * sorted.Count)]:0.0};{sorted[^1]:0.0};{within:0.0};{over};{(within >= 95 && over == 0 ? "PASS" : "FAIL")}"));
                    }
                }

                if (glass)
                    continue;
                rig.Navigation.GoTo(1);
                Strip(rig, System.IO.Path.Combine(dir, $"strip-{style.ToString().ToLowerInvariant()}.png"));
                rig.RunFocus(true);
                rig.Navigation.GoTo((int)IslandPage.Pomodoro);
                rig.Rest();
                Strip(rig, System.IO.Path.Combine(dir, $"strip-{style.ToString().ToLowerInvariant()}-focus.png"));
            }
        });
    }

    // One movement on WPF's own clock; the times between its frames in milliseconds.
    private static List<double> Move(Rig rig)
    {
        List<double> frames = [];
        TimeSpan? last = null;
        var loop = new DispatcherFrame();
        var limit = DateTime.UtcNow.AddSeconds(10);
        void OnFrame(object? sender, EventArgs e)
        {
            var now = ((RenderingEventArgs)e).RenderingTime;
            if (now == last)
                return;
            if (last is { } before)
                frames.Add((now - before).TotalMilliseconds);
            last = now;
            loop.Continue = rig.Window.IsMoving && DateTime.UtcNow < limit;
        }

        rig.Island.Toggle();
        CompositionTarget.Rendering += OnFrame;
        Dispatcher.PushFrame(loop);
        CompositionTarget.Rendering -= OnFrame;
        Assert.False(rig.Window.IsMoving);
        var until = DateTime.UtcNow.AddMilliseconds(120);
        Pump(() => DateTime.UtcNow > until);
        return frames;
    }

    private static void Strip(Rig rig, string path)
    {
        int[] times = [0, 50, 100, 150, 200, 260, 340, 460];
        List<RenderTargetBitmap> shots = [];
        for (var direction = 0; direction < 2; direction++)
        {
            rig.Island.Toggle();
            var at = 0;
            foreach (var time in times)
            {
                for (; at < time; at += 5)
                    rig.Window.Advance(0.005);
                rig.Window.UpdateLayout();
                var shot = new RenderTargetBitmap((int)Math.Ceiling(rig.Window.PanelSize.Width) + 16, (int)Math.Ceiling(rig.Window.PanelSize.Height) + 8, 96, 96, PixelFormats.Pbgra32);
                shot.Render(rig.PillBorder);
                shots.Add(shot);
            }

            while (rig.Window.IsMoving)
                rig.Window.Advance(0.005);
        }

        const double shrink = 0.6;
        var cell = new Size(shots.Max(s => s.PixelWidth) * shrink, shots.Max(s => s.PixelHeight) * shrink);
        var visual = new DrawingVisual();
        using (var draw = visual.RenderOpen())
        {
            draw.DrawRectangle(Brushes.LightSteelBlue, null, new Rect(0, 0, cell.Width * times.Length, cell.Height * 2));
            for (var i = 0; i < shots.Count; i++)
                draw.DrawImage(shots[i], new Rect(i % times.Length * cell.Width, i / times.Length * cell.Height, shots[i].PixelWidth * shrink, shots[i].PixelHeight * shrink));
        }

        var bitmap = new RenderTargetBitmap((int)(cell.Width * times.Length), (int)(cell.Height * 2), 96, 96, PixelFormats.Pbgra32);
        bitmap.Render(visual);
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(bitmap));
        using var file = File.Create(path);
        encoder.Save(file);
    }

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
