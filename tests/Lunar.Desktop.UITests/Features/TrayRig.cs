using System.Globalization;
using System.Windows.Threading;
using Lunar.Application.Abstractions.System;
using Lunar.Application.Settings;
using Lunar.Application.Settings.Models;
using Lunar.Application.Shell;
using Lunar.Application.Shell.Models;
using Lunar.Application.System.Models;
using Lunar.Application.Tests.Fakes;
using Lunar.Desktop.Features.SystemControls;
using Lunar.Desktop.Features.Tray;
using Lunar.Desktop.Glass;
using Lunar.Desktop.UITests.Themes;
using Lunar.Domain.Shared;

namespace Lunar.Desktop.UITests.Features;

/// <summary>The real tray over fakes of Windows, far off the real screen.</summary>
internal sealed class TrayRig : IDisposable
{
    public DockRig.FakeDisplays Displays { get; } = new() { All = [DockRig.Display(DockRig.Main)] };
    public DockRig.FakeFullscreen Fullscreen { get; } = new();
    public DockRig.FakeBackdrop Backdrop { get; } = new();
    public DockRig.FakePanels Panels { get; } = new();
    public FakeWifiService Wifi { get; } = new();
    public FakePower Power { get; } = new();
    public FakeLoad Load { get; } = new();
    public FakeDownloads Downloads { get; } = new();
    public FakeClock Clock { get; } = new();
    public FakeWindowsSettings WindowsSettings { get; } = new();
    public ManualTimer Minute { get; } = new();
    public ManualTimer Forget { get; } = new();
    public ThemeApplierTests.FakeThemeSource Theme { get; } = new();
    public SettingsService Settings { get; }
    public GlassPolicy Glass { get; }
    public TrayPart Part { get; }
    public bool TaskbarAway { get; set; }
    public bool TaskbarSlides { get; set; }
    public FakeVolumeService Volume { get; } = new();
    public FakeBluetoothService Bluetooth { get; } = new();
    public FakeDevices Devices { get; } = new();
    public FakeNetworks Networks { get; } = new();
    public FakeClicks Clicks { get; } = new();

    /// <summary>What happened with the strip at the upper edge, in order.</summary>
    public List<string> Happened { get; } = [];
    public DockRig.FakeStrip Strip { get; }
    public OwnStrip? Told { get; private set; }
    public PixelRect? Island { get; set; }
    public Func<bool>? LowerEdgeAway { get; init; }

    private readonly Action<Action> _post;

    public TrayRig(bool on = true, TraySettings? tray = null, bool highContrast = false)
    {
        var ui = Dispatcher.CurrentDispatcher;
        SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext(ui));
        _post = work =>
        {
            if (ui.CheckAccess())
                work();
            else
                ui.BeginInvoke(work);
        };
        Settings = new SettingsService(new SettingsWindowTests.Repository { Stored = LunarSettings.Defaults with { Tray = (tray ?? new TraySettings()) with { Enabled = on } } });
        Settings.LoadAsync(CancellationToken.None).GetAwaiter().GetResult();
        Strip = new DockRig.FakeStrip(Happened);
        Glass = new GlassPolicy(Theme, _post, () => highContrast);
        Part = new TrayPart(Settings, Displays, Fullscreen, Backdrop, Glass, Strip, strip =>
        {
            Told = strip;
            Happened.Add(strip is null ? "nobody's" : "ours");
        }, () => Clicks, NewModel, () => new UsageViewModel(Load, _post), () => (TaskbarAway, TaskbarSlides), null, _post)
        { OpenIsland = () => Island, IsLowerEdgeAway = () => LowerEdgeAway?.Invoke() == true };
    }

    public TrayWindow Window => Part.Window ?? throw new InvalidOperationException("The tray is off.");

    public TrayViewModel Model => (TrayViewModel)Window.DataContext;

    public UsageWindow Usage => Part.Usage ?? throw new InvalidOperationException("The usage panel is off.");

    public UsageViewModel UsageModel => (UsageViewModel)Usage.DataContext;

    public TrayViewModel NewModel() => new(Settings, Clock, Wifi, Power, new SystemPageViewModel(Volume, Wifi, Bluetooth, Clock, WindowsSettings, _post), Devices, Networks, Downloads, Panels, WindowsSettings,
        _post, Minute, Forget);

    public FlyoutWindow Flyout => Part.Flyout ?? throw new InvalidOperationException("No panel is open.");

    /// <summary>A click with the mouse somewhere on the screen, as the watcher tells it.</summary>
    public void ClickAt(int x, int y, bool onLunar = false)
    {
        Clicks.Tell(new PointerClick(new PixelPoint(x, y), new PixelPoint(x, y), onLunar, 4, 4));
        DockRig.Pump();
    }

    public void Start()
    {
        Part.Start();
        DockRig.Pump();
    }

    public void Change(Func<TraySettings, TraySettings> change)
    {
        var saved = Settings.UpdateAsync(s => s with { Tray = change(s.Tray) }, CancellationToken.None);
        DockRig.Until(() => saved.IsCompleted);
        DockRig.Pump();
    }

    /// <summary>The glass on the screen, in pixels.</summary>
    public PixelRect GlassArea(TrayPanelWindow? panel = null)
    {
        var glass = (panel ?? Window).Glass;
        var from = glass.PointToScreen(new System.Windows.Point(0, 0));
        var to = glass.PointToScreen(new System.Windows.Point(glass.ActualWidth, glass.ActualHeight));
        return new PixelRect((int)Math.Round(from.X), (int)Math.Round(from.Y), (int)Math.Round(to.X - from.X), (int)Math.Round(to.Y - from.Y));
    }

    public void Dispose()
    {
        Part.Dispose();
        Glass.Dispose();
        Settings.Dispose();
    }

    internal sealed class FakeClock : ILocaleClock
    {
        public DateTimeOffset LocalNow { get; set; } = new(2027, 1, 2, 9, 5, 30, TimeSpan.FromHours(7));

        public CultureInfo Culture { get; set; } = CultureInfo.GetCultureInfo("en-US");

        public TimeZoneInfo TimeZone => TimeZoneInfo.Utc;

        public void Refresh()
        {
        }
    }

    internal sealed class FakePower : IPowerSource
    {
        public bool Runs { get; private set; }

        public event Action<PowerReading>? Changed;

        public void Tell(PowerReading reading) => Changed?.Invoke(reading);

        public Result Start()
        {
            Runs = true;
            return Result.Success();
        }

        public void Stop() => Runs = false;

        public void Dispose() => Runs = false;
    }

    internal sealed class FakeLoad : IPcLoadSource
    {
        public bool Runs { get; private set; }

        public event Action<PcLoad>? Changed;

        public void Tell(PcLoad load) => Changed?.Invoke(load);

        public Result Start()
        {
            Runs = true;
            return Result.Success();
        }

        public void Stop() => Runs = false;

        public void Dispose() => Runs = false;
    }

    internal sealed class FakeDownloads : IDownloadSource
    {
        /// <summary>What is followed now; null while nothing runs.</summary>
        public (bool Browsers, bool Steam)? Followed { get; private set; }

        public bool Runs => Followed is not null and not (false, false);

        public event Action<DownloadReading>? Changed;

        public void Tell(DownloadReading reading) => Changed?.Invoke(reading);

        public Result Follow(bool browsers, bool steam)
        {
            Followed = (browsers, steam);
            return Result.Success();
        }

        public void Pause() => Followed = null;

        public void Dispose() => Followed = null;
    }

    internal sealed class FakeDevices : IBluetoothDevices
    {
        public bool Runs { get; private set; }

        public event Action<IReadOnlyList<ConnectedDevice>>? Changed;

        public void Tell(params ConnectedDevice[] devices) => Changed?.Invoke(devices);

        public Result Start()
        {
            Runs = true;
            return Result.Success();
        }

        public void Stop() => Runs = false;

        public void Dispose() => Runs = false;
    }

    internal sealed class FakeNetworks : IWifiNetworks
    {
        public IReadOnlyList<WifiNetwork> Found { get; set; } = [];

        public ErrorCode? Refusal { get; set; }

        public int Reads { get; private set; }

        public int Scans { get; private set; }

        public TaskCompletionSource<Result>? Joining { get; private set; }

        public string? Joined { get; private set; }

        public Task<Result<IReadOnlyList<WifiNetwork>>> ReadAsync(CancellationToken ct)
        {
            Reads++;
            return Task.FromResult(Refusal is { } code ? Result.Failure<IReadOnlyList<WifiNetwork>>(new OperationError(code, "no")) : Result.Success(Found));
        }

        public Task<Result> ScanAsync(CancellationToken ct)
        {
            Scans++;
            return Task.FromResult(Result.Success());
        }

        public Task<Result> JoinAsync(string name, CancellationToken ct)
        {
            Joined = name;
            Joining = new TaskCompletionSource<Result>();
            return Joining.Task;
        }
    }

    internal sealed class FakeClicks : Lunar.Application.Abstractions.Shell.IPointerClickWatcher
    {
        public bool Runs { get; private set; }

        public event Action<PointerClick>? Clicked;

        public void Tell(PointerClick click)
        {
            if (Runs)
                Clicked?.Invoke(click);
        }

        public Result Start()
        {
            Runs = true;
            return Result.Success();
        }

        public void Stop() => Runs = false;

        public void Dispose() => Runs = false;
    }

    internal sealed class FakeWindowsSettings : ISystemSettingsLauncher
    {
        public List<SettingsPage> Opened { get; } = [];

        public bool Refuses { get; set; }

        public Task<Result> OpenAsync(SettingsPage page, CancellationToken ct)
        {
            Opened.Add(page);
            return Task.FromResult(Refuses ? Result.Failure(new OperationError(ErrorCode.Unexpected, "no")) : Result.Success());
        }
    }
}
