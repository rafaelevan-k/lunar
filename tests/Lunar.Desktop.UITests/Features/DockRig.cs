using System.Windows;
using System.Windows.Threading;
using Lunar.Application.Abstractions.Shell;
using Lunar.Application.Dock;
using Lunar.Application.Settings;
using Lunar.Application.Settings.Models;
using Lunar.Application.Shell.Models;
using Lunar.Desktop.Features.Dock;
using Lunar.Desktop.Glass;
using Lunar.Desktop.UITests.Themes;
using Lunar.Domain.Shared;

namespace Lunar.Desktop.UITests.Features;

/// <summary>The real dock over fakes of Windows, far off the real screen. <see cref="Happened"/> has what was done to Windows, in order.</summary>
internal sealed class DockRig : IDisposable
{
    public const string Main = "\\\\.\\DISPLAY1";

    public List<string> Happened { get; } = [];
    public FakeDisplays Displays { get; }
    public FakeFullscreen Fullscreen { get; } = new();
    public FakeTaskbar Taskbar { get; }

    /// <summary>Where the pointer is; far from every display at first.</summary>
    public PixelPoint Pointer { get; set; } = new(-1, -1);

    public MediaPillTests.FakeTimer EdgeTimer { get; } = new();

    public FakeBackdrop Backdrop { get; } = new();
    public FakePanels Panels { get; } = new();
    public FakeApps Apps { get; } = new();
    public FakeKeys Keys { get; } = new();
    public FakeReturn Previous { get; } = new();
    public ThemeApplierTests.FakeThemeSource Theme { get; } = new();
    public SettingsService Settings { get; }
    public GlassPolicy Glass { get; }
    public DockPart Part { get; }

    public DockRig(bool on = true, bool highContrast = false, LunarSettings? settings = null, bool realGlass = false)
    {
        // As in the app: what is awaited on this thread goes on here.
        var ui = Dispatcher.CurrentDispatcher;
        SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext(ui));
        void Post(Action work)
        {
            if (ui.CheckAccess())
                work();
            else
                ui.BeginInvoke(work);
        }

        Displays = new FakeDisplays { All = [Display(Main)] };
        Taskbar = new FakeTaskbar(Happened);
        settings ??= LunarSettings.Defaults;
        Settings = new SettingsService(new SettingsWindowTests.Repository { Stored = settings with { Dock = settings.Dock with { Enabled = on } } });
        Settings.LoadAsync(CancellationToken.None).GetAwaiter().GetResult();
        Glass = new GlassPolicy(Theme, Post, () => highContrast);
        Part = new DockPart(Settings, Displays, Fullscreen, Taskbar, realGlass ? new Lunar.Windows.Capture.ScreenBackdrop() : Backdrop, Glass, () => new DockViewModel(Settings!, Apps, Apps, Panels, Post),
            _ =>
            {
                Happened.Add("prepare");
                return Task.CompletedTask;
            }, null, Post, shortcut: Keys, previous: Previous, pointer: () => Pointer, edgeTimer: EdgeTimer);
    }

    public DockWindow Window => Part.Window ?? throw new InvalidOperationException("The dock is off.");

    /// <summary>The scale the windows of this test run have.</summary>
    public static int Dpi { get; } = (int)Math.Round(System.Windows.Media.VisualTreeHelper.GetDpi(new System.Windows.Media.DrawingVisual()).PixelsPerInchX);

    /// <summary>A display far left of the real ones, so nothing is seen.</summary>
    public static DisplayInfo Display(string id, int? dpi = null, int width = 1920, int height = 1080, int x = -20000, bool main = true) =>
        new(id, main, new PixelRect(x, 0, width, height), new PixelRect(x, 0, width, height - 48), dpi ?? Dpi, dpi ?? Dpi);

    public void Start()
    {
        Part.Start();
        Settle();
    }

    public void Change(Func<LunarSettings, LunarSettings> change)
    {
        var saved = Settings.UpdateAsync(change, CancellationToken.None);
        Until(() => saved.IsCompleted);
        Settle();
    }

    public void Settle()
    {
        Until(() => Part.Settled.IsCompleted);
        if (Part.Window?.DataContext is DockViewModel model)
            Until(() => model.Settled.IsCompleted);
        Pump();
    }

    public DockViewModel Model => (DockViewModel)Window.DataContext;

    public AppPlace App(string key) => Model.Places.OfType<AppPlace>().Single(place => place.Key == key);

    public string Row => string.Join(' ', Model.Places.Select(place => place is AppPlace app ? app.Key : place is StartPlace ? "<" : ">"));

    public void Open(params AppWindow[] windows)
    {
        Apps.Windows = windows;
        Apps.Raise();
        Settle();
        Settle();
    }

    public static void Until(Func<bool> done)
    {
        var end = Environment.TickCount64 + 5000;
        while (!done())
        {
            if (Environment.TickCount64 > end)
                throw new TimeoutException();
            Pump();
            Thread.Sleep(2);
        }
    }

    /// <summary>A popup, as any menu is one: on a PC with an accessibility client, that client listens to Lunar from here on.</summary>
    public static void WakeAccessibility()
    {
        var at = new System.Windows.Controls.Button();
        var window = new Window { Content = at, Width = 200, Height = 100, Left = -20000, Top = 0, ShowActivated = false, ShowInTaskbar = false };
        window.Show();
        var popup = new System.Windows.Controls.Primitives.Popup { PlacementTarget = at, Child = new System.Windows.Controls.TextBlock { Text = "x" }, IsOpen = true };
        Pump();
        Thread.Sleep(300);
        Pump();
        popup.IsOpen = false;
        window.Close();
    }

    /// <summary>Whether it goes away: something that is just ending may still hold it for a moment.</summary>
    public static bool IsGone(WeakReference thing)
    {
        var end = Environment.TickCount64 + 5000;
        while (thing.IsAlive && Environment.TickCount64 < end)
        {
            Collect();
            Thread.Sleep(20);
        }

        return !thing.IsAlive;
    }

    /// <summary>Everything that nothing holds any more is gone after this.</summary>
    public static void Collect()
    {
        for (var i = 0; i < 5; i++)
        {
            Pump();
            GC.Collect();
            GC.WaitForPendingFinalizers();
        }
    }

    public static void Pump() => Dispatcher.CurrentDispatcher.Invoke(() => { }, DispatcherPriority.ContextIdle);

    public void Dispose()
    {
        Part.Dispose();
        Glass.Dispose();
        Settings.Dispose();
    }

    internal sealed class FakeDisplays : IWindowEnvironment
    {
        public IReadOnlyList<DisplayInfo> All { get; set; } = [];

        public event Action? DisplaysChanged;

        public int Listeners => DisplaysChanged?.GetInvocationList().Length ?? 0;

        public void Raise() => DisplaysChanged?.Invoke();

        public Result Start() => Result.Success();

        public Result<IReadOnlyList<DisplayInfo>> GetDisplays() => Result.Success(All);

        public void Dispose()
        {
        }
    }

    internal sealed class FakeFullscreen : IFullscreenMonitor
    {
        public string? Filled { get; set; }

        public event Action? Changed;

        public int Listeners => Changed?.GetInvocationList().Length ?? 0;

        public void Fill(string? display)
        {
            Filled = display;
            Changed?.Invoke();
        }

        public Result Start() => Result.Success();

        public Result<bool> IsFullscreen(string displayId) => Result.Success(displayId == Filled);

        /// <summary>The display on which a maximized window reaches down to the edge.</summary>
        public string? Taken { get; private set; }

        public void Take(string? display)
        {
            Taken = display;
            Changed?.Invoke();
        }

        public Result<bool> IsLowerEdgeTaken(string displayId) => Result.Success(displayId == Taken);

        public void Dispose()
        {
        }
    }

    internal sealed class FakeTaskbar(List<string> happened) : ITaskbarAway
    {
        public bool Refuses { get; set; }

        public bool IsAway { get; private set; }

        public event Action? Lost;

        /// <summary>The display that it is kept away from.</summary>
        public PixelRect? From { get; private set; }

        public Task StepAsideAsync(PixelRect display)
        {
            if (IsAway && display == From)
                return Task.CompletedTask; // as the real one
            happened.Add("taskbar away");
            (From, IsAway) = (display, !Refuses);
            return Task.CompletedTask;
        }

        public Task ComeBackAsync()
        {
            happened.Add("taskbar back");
            (From, IsAway) = (null, false);
            return Task.CompletedTask;
        }

        public void ComeBack()
        {
            IsAway = false;
            Lost?.Invoke();
        }
    }

    internal sealed class FakeStrip(List<string> happened) : IScreenStrip
    {
        public bool Refuses { get; set; }

        public int? Height { get; private set; }

        public Result Reserve(nint window, DisplayInfo display, StripEdge edge, int height)
        {
            happened.Add((edge == StripEdge.Upper ? "upper strip " : "strip ") + height);
            if (Refuses)
                return Result.Failure(new OperationError(ErrorCode.Unsupported, "no"));
            Height = height;
            return Result.Success();
        }

        public void Release()
        {
            if (Height is not null)
                happened.Add("strip back");
            Height = null;
        }

        public void Dispose()
        {
        }
    }

    internal sealed class FakeBackdrop : IScreenBackdrop
    {
        public List<FakeWatch> Watches { get; } = [];

        /// <summary>The colour of the whole screen.</summary>
        public int Fill { get; init; }

        public IBackdropWatch Watch(Action<BackdropPicture> changed)
        {
            var watch = new FakeWatch(changed) { Fill = Fill };
            Watches.Add(watch);
            return watch;
        }
    }

    internal sealed class FakeWatch(Action<BackdropPicture> changed) : IBackdropWatch
    {
        public PixelRect? Area { get; private set; }

        public int Fill { get; init; }

        public int Blur { get; private set; }

        public bool IsDisposed { get; private set; }

        public void Look(PixelRect area, int blur)
        {
            Area = area;
            Blur = blur;
            changed(new BackdropPicture(area, area.Width / 2, area.Height / 2, [.. Enumerable.Repeat(Fill, area.Width / 2 * (area.Height / 2))]));
        }

        public void Pause() => Area = null;

        public void Dispose() => IsDisposed = true;
    }

    /// <summary>Windows and installed apps in one. "gone" is an app that no longer exists.</summary>
    internal sealed class FakeApps : IAppWindows, IAppCatalog
    {
        public IReadOnlyList<AppWindow> Windows { get; set; } = [];

        public System.Collections.Concurrent.ConcurrentQueue<string> Asked { get; } = new();

        public Lunar.Domain.Shared.ErrorCode? Refuses { get; set; }

        public bool Runs { get; private set; }

        public event Action? Changed;

        public int Listeners => Changed?.GetInvocationList().Length ?? 0;

        public void Raise() => Changed?.Invoke();

        public Result Start()
        {
            Runs = true;
            return Result.Success();
        }

        public void Stop() => Runs = false;

        public IReadOnlyList<AppWindow> Read() => Windows;

        public Result BringForward(long window) => Ask("front " + window);

        public Result Minimize(long window) => Ask("minimize " + window);

        public Result Close(long window) => Ask("close " + window);

        public Result Open(string app) => Ask("open " + app);

        public Task<AppFace?> DescribeAsync(string app, CancellationToken ct) =>
            Task.FromResult(app == "gone" ? null : new AppFace("The " + app, app == "plain" ? null : Picture(app)));

        public IReadOnlyList<string> OnTaskbar() => ["mail"];

        public void Dispose()
        {
        }

        private Result Ask(string what)
        {
            Asked.Enqueue(what);
            return Refuses is { } code ? Result.Failure(new OperationError(code, "no")) : Result.Success();
        }

        // A coloured square with a round hole, so pictures can be told apart.
        private static AppIcon Picture(string app)
        {
            var hash = app.Aggregate(17, (sum, c) => (sum * 31) + c);
            var pixels = new byte[48 * 48 * 4];
            for (var i = 0; i < 48 * 48; i++)
            {
                var (x, y) = ((i % 48) - 24, (i / 48) - 24);
                var hole = (x * x) + (y * y) < 110;
                (pixels[i * 4], pixels[(i * 4) + 1], pixels[(i * 4) + 2], pixels[(i * 4) + 3]) =
                    hole ? ((byte)255, (byte)255, (byte)255, (byte)255) : ((byte)(60 + (hash & 127)), (byte)(60 + ((hash >> 7) & 127)), (byte)(60 + ((hash >> 14) & 127)), (byte)255);
            }

            return new AppIcon(48, 48, pixels);
        }
    }

    internal sealed class FakeKeys : Lunar.Application.Abstractions.System.IGlobalShortcut
    {
        public Lunar.Application.Shell.Shortcut? Current { get; private set; }

        public event Action? Pressed;

        public void Press() => Pressed?.Invoke();

        public Task<Result> RegisterAsync(Lunar.Application.Shell.Shortcut shortcut, CancellationToken ct)
        {
            Current = shortcut;
            return Task.FromResult(Result.Success());
        }

        public void Unregister() => Current = null;

        public void Dispose()
        {
        }
    }

    internal sealed class FakeReturn : IForegroundReturn
    {
        public int Returned { get; private set; }

        public void Remember()
        {
        }

        public void Forget()
        {
        }

        public bool Return()
        {
            Returned++;
            return true;
        }
    }

    internal sealed class FakePanels : IShellPanels
    {
        public int Starts { get; private set; }

        public Result OpenStart()
        {
            Starts++;
            return Result.Success();
        }

        public int Icons { get; private set; }

        public bool Refuses { get; set; }

        public TrayIconsPlace? Place { get; private set; }

        public Task<Result> ToggleTrayIconsAsync(TrayIconsPlace? place, CancellationToken ct)
        {
            Icons++;
            Place = place;
            return Task.FromResult(Refuses ? Result.Failure(new OperationError(ErrorCode.Unsupported, "no")) : Result.Success());
        }
    }
}
