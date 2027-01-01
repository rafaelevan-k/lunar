using System.Globalization;
using System.Windows.Threading;
using Lunar.Application.Abstractions.System;
using Lunar.Application.Settings;
using Lunar.Application.Settings.Models;
using Lunar.Application.Shell.Models;
using Lunar.Application.Tests.Fakes;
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
    public bool HasSystemPage { get; set; }
    public int PagesOpened { get; private set; }
    public PixelRect? Island { get; set; }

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
        Glass = new GlassPolicy(Theme, null, _post, () => highContrast);
        Part = new TrayPart(Settings, Displays, Fullscreen, Backdrop, Glass, NewModel, () => (TaskbarAway, TaskbarSlides), null, _post) { OpenIsland = () => Island };
    }

    public TrayWindow Window => Part.Window ?? throw new InvalidOperationException("The tray is off.");

    public TrayViewModel Model => (TrayViewModel)Window.DataContext;

    public TrayViewModel NewModel() => new(Settings, Clock, Wifi, Power, Load, Downloads, Panels, WindowsSettings, () =>
    {
        if (HasSystemPage)
            PagesOpened++;
        return HasSystemPage;
    }, _post, Minute, Forget);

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
    public PixelRect GlassArea()
    {
        var from = Window.Glass.PointToScreen(new System.Windows.Point(0, 0));
        var to = Window.Glass.PointToScreen(new System.Windows.Point(Window.Glass.ActualWidth, Window.Glass.ActualHeight));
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
