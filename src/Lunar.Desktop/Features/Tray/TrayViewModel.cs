using System.ComponentModel;
using System.Globalization;
using System.Windows.Input;
using Lunar.Application.Abstractions.Shell;
using Lunar.Application.Abstractions.System;
using Lunar.Application.Settings;
using Lunar.Application.System;
using Lunar.Application.System.Models;
using Lunar.Desktop.Features.SystemControls;
using Lunar.Desktop.Resources;
using Lunar.Desktop.Shell;

namespace Lunar.Desktop.Features.Tray;

/// <summary>
/// What the floating tray shows (ADR-0049, ADR-0050): the clock, Wi-Fi, sound, the battery and running downloads,
/// the panels that open from them, and the way to the tray icons of other apps. Everything runs only between <see cref="Resume"/> and <see cref="Pause"/>. UI thread only.
/// </summary>
internal sealed class TrayViewModel : INotifyPropertyChanged, IDisposable
{
    private static readonly TimeSpan ProblemTime = TimeSpan.FromSeconds(6);

    private readonly SettingsService _settings;
    private readonly ILocaleClock _clock;
    private readonly IWifiService _wifi;
    private readonly IPowerSource _power;
    private readonly IDownloadSource _downloads;
    private readonly IShellPanels _panels;
    private readonly ISystemSettingsLauncher _windows;
    private readonly Action<Action> _post;
    private readonly IOneShotTimer _minute;
    private readonly IOneShotTimer _forget;
    private readonly CancellationTokenSource _lifetime = new();
    private IDisposable? _wifiChanges;
    private WifiState? _wifiState;
    private PowerReading? _battery;
    private DownloadReading _lastDownloads;
    private DateTime _day;
    private bool _running;
    private (bool Browsers, bool Steam) _following;
    private bool _disposed;

    /// <param name="controls">Sound, and the switches of Wi-Fi and Bluetooth. Used by nobody else: it is started and disposed here.</param>
    /// <param name="power">Used by nobody else: it is started and stopped here.</param>
    public TrayViewModel(SettingsService settings, ILocaleClock clock, IWifiService wifi, IPowerSource power, SystemPageViewModel controls, IBluetoothDevices devices, IWifiNetworks networks, IDownloadSource downloads, IShellPanels panels, ISystemSettingsLauncher windows,
        Action<Action> post, IOneShotTimer minute, IOneShotTimer forget)
    {
        ArgumentNullException.ThrowIfNull(settings);
        ArgumentNullException.ThrowIfNull(clock);
        ArgumentNullException.ThrowIfNull(wifi);
        ArgumentNullException.ThrowIfNull(power);
        ArgumentNullException.ThrowIfNull(downloads);
        ArgumentNullException.ThrowIfNull(panels);
        ArgumentNullException.ThrowIfNull(windows);
        ArgumentNullException.ThrowIfNull(controls);
        ArgumentNullException.ThrowIfNull(post);
        ArgumentNullException.ThrowIfNull(minute);
        ArgumentNullException.ThrowIfNull(forget);
        _settings = settings;
        _clock = clock;
        _wifi = wifi;
        _power = power;
        _downloads = downloads;
        _panels = panels;
        _windows = windows;
        Controls = controls;
        Calendar = new CalendarViewModel(clock);
        Bluetooth = new TrayBluetooth(devices, controls, post);
        Networks = new WifiListViewModel(networks, OpenWindows);
        _post = post;
        _minute = minute;
        _forget = forget;
        ClockCommand = Opens(TrayFlyout.Calendar);
        WifiCommand = Opens(TrayFlyout.Wifi);
        BluetoothCommand = Opens(TrayFlyout.Bluetooth);
        VolumeCommand = Opens(TrayFlyout.Volume);
        BatteryCommand = Opens(TrayFlyout.Battery);
        DownloadsCommand = Opens(TrayFlyout.Downloads);
        ClockSettingsCommand = OpensSettings(SettingsPage.DateAndTime);
        WifiSettingsCommand = OpensSettings(SettingsPage.Wifi);
        BluetoothSettingsCommand = OpensSettings(SettingsPage.Bluetooth);
        VolumeSettingsCommand = OpensSettings(SettingsPage.Sound);
        BatterySettingsCommand = OpensSettings(SettingsPage.Power);
        TrayIconsCommand = new RelayCommand(() =>
        {
            FlyoutUnwanted?.Invoke();
            var place = IconsPlace?.Invoke();
            Ask(ct => _panels.ToggleTrayIconsAsync(place, ct), Strings.Get("Tray.ProblemIcons"));
        });
        controls.PropertyChanged += OnControls;
        _ = controls.InitializeAsync(); // never throws
        _settings.Changed += OnSettingsChanged;
    }

    public event PropertyChangedEventHandler? PropertyChanged;

    /// <summary>The user wants this panel, or no longer wants it.</summary>
    public event Action<TrayFlyout>? FlyoutWanted;

    /// <summary>Whatever panel is open is in the way now.</summary>
    public event Action? FlyoutUnwanted;

    public ICommand ClockCommand { get; }

    public ICommand WifiCommand { get; }

    public ICommand BluetoothCommand { get; }

    public ICommand VolumeCommand { get; }

    public ICommand BatteryCommand { get; }

    public ICommand DownloadsCommand { get; }

    public ICommand ClockSettingsCommand { get; }

    public ICommand WifiSettingsCommand { get; }

    public ICommand BluetoothSettingsCommand { get; }

    public ICommand VolumeSettingsCommand { get; }

    public ICommand BatterySettingsCommand { get; }

    /// <summary>Sound, and the switches of Wi-Fi and Bluetooth, as on the page of the island.</summary>
    public SystemPageViewModel Controls { get; }

    public CalendarViewModel Calendar { get; }

    public TrayBluetooth Bluetooth { get; }

    public WifiListViewModel Networks { get; }

    /// <summary>The panel that is open.</summary>
    public TrayFlyout? OpenFlyout { get; private set; }

    internal void ShowOpen(TrayFlyout? flyout)
    {
        if (flyout == TrayFlyout.Calendar)
            Calendar.ShowToday();
        if (flyout == TrayFlyout.Wifi)
            Networks.Open();
        else
            Networks.Close();
        OpenFlyout = flyout;
        Changed(nameof(OpenFlyout));
    }

    public bool HasVolume => Controls.IsVolumeLoaded && Controls.IsVolumeAvailable;

    /// <summary>A speaker with as many waves as it is loud.</summary>
    public string VolumeGlyph => Controls.IsMuted ? "\uE74F" : Controls.VolumePercent switch
    {
        < 1 => "\uE992",
        < 34 => "\uE993",
        < 67 => "\uE994",
        _ => "\uE995"
    };

    public string VolumeName => Strings.Format("Tray.VolumeName", Controls.VolumeText);

    public ICommand TrayIconsCommand { get; }

    /// <summary>Where Windows' panel belongs; the window knows.</summary>
    internal Func<TrayIconsPlace?>? IconsPlace { get; set; }

    public string TimeText { get; private set; } = string.Empty;

    public string DateText { get; private set; } = string.Empty;

    /// <summary>The full date, for the tooltip and a screen reader.</summary>
    public string ClockName { get; private set; } = string.Empty;

    /// <summary>This PC has a Wi-Fi adapter.</summary>
    public bool HasWifi => _wifiState is { Capability: not (CapabilityStatus.Unsupported or CapabilityStatus.Unavailable), Radio: not RadioState.Unavailable };

    public bool IsWifiConnected => _wifiState?.Connectivity == WifiConnectivity.Connected;

    public bool IsWifiOff => _wifiState?.Radio == RadioState.Disabled;

    public string WifiName => IsWifiOff ? Strings.Get("Tray.WifiOff") : IsWifiConnected ? Strings.Get("Tray.WifiConnected") : Strings.Get("Tray.WifiNotConnected");

    public bool HasBattery => _battery is not null;

    public bool IsCharging => _battery?.OnCharger == true;

    public int BatteryPercent => _battery?.Percent ?? 0;

    public string BatteryText => BatteryPercent.ToString(CultureInfo.InvariantCulture) + "%";

    public string BatteryName => Strings.Format(IsCharging ? "Tray.BatteryCharging" : "Tray.Battery", BatteryPercent);

    /// <summary>Plugged in or not, in words.</summary>
    public string BatterySourceText => Strings.Get(IsCharging ? "Tray.OnCharger" : "Tray.OnBattery");

    /// <summary>Downloads are followed at all.</summary>
    public bool ShowsDownloads => _settings.Current.Tray is { BrowserDownloads: true } or { SteamDownloads: true };

    public bool IsDownloading => _lastDownloads != default;

    /// <summary>How much of everything is there, 0 to 100; null when nothing runs or no size is known.</summary>
    public double? DownloadPercent
    {
        get
        {
            var known = new[] { _lastDownloads.Browsers, _lastDownloads.Steam }.Where(progress => progress?.Total > 0).ToList();
            return known.Count == 0 ? null : Math.Clamp(100.0 * known.Sum(progress => progress!.Done) / known.Sum(progress => progress!.Total!.Value), 0, 100);
        }
    }

    public string DownloadsName => !IsDownloading ? Strings.Get("Tray.DownloadsIdle")
        : DownloadPercent is { } percent ? Strings.Format("Tray.DownloadsRunning", Math.Floor(percent).ToString("0", CultureInfo.InvariantCulture))
        : Strings.Get("Tray.DownloadsUnknown");

    /// <summary>The bars for the browsers and for Steam; each is only there while something is downloaded.</summary>
    public IReadOnlyList<TrayDownload> Downloads { get; } = [new(Strings.Get("Tray.Browsers")), new(Strings.Get("Tray.Steam"))];

    /// <summary>Nothing moves.</summary>
    public bool IsStill { get; private set; }

    internal void SetStill(bool still)
    {
        if (IsStill == still)
            return;
        IsStill = still;
        Changed(nameof(IsStill));
    }

    /// <summary>Why the last click did nothing; null again after some seconds.</summary>
    public string? Problem { get; private set; }

    public bool HasProblem => Problem is not null;

    /// <summary>The last click has been carried out; for tests.</summary>
    internal Task Settled { get; private set; } = Task.CompletedTask;

    /// <summary>The tray can be seen: everything is read again and followed.</summary>
    public void Resume()
    {
        if (_running || _disposed)
            return;
        _running = true;
        Tick();
        _wifiChanges = _wifi.Changes.Subscribe(new Listener(state => _post(() => ShowWifi(state))));
        _ = ReadWifiAsync();
        _power.Changed += OnPower;
        _power.Start(); // a failure is the same as no battery
        Bluetooth.Resume();
        FollowDownloads();
    }

    /// <summary>The tray cannot be seen: nothing runs.</summary>
    public void Pause()
    {
        if (!_running)
            return;
        _running = false;
        _minute.Cancel();
        _wifiChanges?.Dispose();
        _wifiChanges = null;
        _power.Changed -= OnPower;
        _power.Stop();
        Bluetooth.Pause();
        FollowDownloads();
    }

    // Nothing is read for a bar that is turned off.
    private void FollowDownloads()
    {
        var tray = _settings.Current.Tray;
        var wanted = _running ? (tray.BrowserDownloads, tray.SteamDownloads) : (false, false);
        if (wanted == _following)
            return;
        var before = _following;
        _following = wanted;
        if (before == (false, false))
            _downloads.Changed += OnDownloads;
        if (_running)
            _downloads.Follow(wanted.Item1, wanted.Item2); // what is turned off is forgotten there too
        else
            _downloads.Pause();
        if (wanted == (false, false))
            _downloads.Changed -= OnDownloads;
        ShowDownloads(new DownloadReading(wanted.Item1 ? _lastDownloads.Browsers : null, wanted.Item2 ? _lastDownloads.Steam : null));
    }

    private void OnDownloads(DownloadReading reading) => _post(() => ShowDownloads(new DownloadReading(_following.Browsers ? reading.Browsers : null, _following.Steam ? reading.Steam : null)));

    private void ShowDownloads(DownloadReading reading)
    {
        _lastDownloads = reading;
        Downloads[0].Show(reading.Browsers, _clock.Culture);
        Downloads[1].Show(reading.Steam, _clock.Culture);
        Changed(nameof(ShowsDownloads), nameof(IsDownloading), nameof(DownloadPercent), nameof(DownloadsName));
    }

    private void OnSettingsChanged(object? sender, SettingsChangedEventArgs e)
    {
        if (e.Previous.Tray == e.Current.Tray)
            return;
        _post(() =>
        {
            if (_disposed)
                return;
            FollowDownloads();
            Changed(nameof(ShowsDownloads));
        });
    }

    public void Dispose()
    {
        if (_disposed)
            return;
        Pause();
        _disposed = true;
        _settings.Changed -= OnSettingsChanged;
        _lifetime.Cancel();
        _lifetime.Dispose();
        _minute.Dispose();
        _forget.Dispose();
        _power.Dispose();
        Networks.Dispose();
        Bluetooth.Dispose();
        Controls.PropertyChanged -= OnControls;
        Controls.Dispose();
    }

    private void Tick()
    {
        if (!_running)
            return;
        var now = _clock.LocalNow;
        var culture = _clock.Culture;
        TimeText = ClockFormat.FormatTime(now, culture);
        DateText = ClockFormat.FormatShortDate(now, culture);
        if (_day != now.Date)
        {
            _day = now.Date;
            Calendar.ShowToday();
        }

        ClockName = Strings.Format("System.ClockLabel", TimeText, ClockFormat.FormatDate(now, culture));
        Changed(nameof(TimeText), nameof(DateText), nameof(ClockName));
        _minute.Schedule(ClockFormat.UntilNextMinute(now) + TimeSpan.FromMilliseconds(20), Tick);
    }

    private async Task ReadWifiAsync()
    {
        var read = await _wifi.GetAsync(_lifetime.Token).ConfigureAwait(false);
        if (read.IsSuccess)
            _post(() => ShowWifi(read.Value));
    }

    private void ShowWifi(WifiState state)
    {
        if (!_running || _wifiState == state)
            return;
        _wifiState = state;
        Networks.Refresh();
        Changed(nameof(HasWifi), nameof(IsWifiConnected), nameof(IsWifiOff), nameof(WifiName));
    }

    private void OnPower(PowerReading reading) => _post(() =>
    {
        if (!_running)
            return;
        _battery = reading;
        Changed(nameof(HasBattery), nameof(IsCharging), nameof(BatteryPercent), nameof(BatteryText), nameof(BatteryName), nameof(BatterySourceText));
    });

    private void OnControls(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(SystemPageViewModel.VolumeText) or nameof(SystemPageViewModel.IsVolumeAvailable) or nameof(SystemPageViewModel.IsVolumeLoaded))
            Changed(nameof(HasVolume), nameof(VolumeGlyph), nameof(VolumeName));
    }

    private RelayCommand Opens(TrayFlyout flyout) => new(() => FlyoutWanted?.Invoke(flyout));

    private RelayCommand OpensSettings(SettingsPage page) => new(() => OpenWindows(page));

    private void OpenWindows(SettingsPage page)
    {
        FlyoutUnwanted?.Invoke();
        Ask(ct => _windows.OpenAsync(page, ct), Strings.Get("Tray.ProblemSettings"));
    }

    private void Ask(Func<CancellationToken, Task<Domain.Shared.Result>> ask, string problem)
    {
        if (!_disposed)
            Settled = AskAsync();

        async Task AskAsync()
        {
            var token = _lifetime.Token;
            var done = await Task.Run(() => ask(token), token);
            if (done.IsFailure && done.Error!.Code != Domain.Shared.ErrorCode.Cancelled)
                _post(() => Say(problem));
        }
    }

    private void Say(string? text)
    {
        if (_disposed)
            return;
        Problem = text;
        Changed(nameof(Problem), nameof(HasProblem));
        if (text is not null)
            _forget.Schedule(ProblemTime, () => Say(null));
    }

    private void Changed(params string[] names)
    {
        foreach (var name in names)
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
    }

    private sealed class Listener(Action<WifiState> next) : IObserver<WifiState>
    {
        public void OnNext(WifiState value) => next(value);

        public void OnError(Exception error)
        {
            // the last state stays
        }

        public void OnCompleted()
        {
            // the service closes with Lunar
        }
    }
}
