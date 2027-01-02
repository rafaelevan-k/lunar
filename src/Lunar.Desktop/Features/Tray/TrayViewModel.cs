using System.ComponentModel;
using System.Globalization;
using System.Windows.Input;
using Lunar.Application.Abstractions.Shell;
using Lunar.Application.Abstractions.System;
using Lunar.Application.Settings;
using Lunar.Application.System;
using Lunar.Application.System.Models;
using Lunar.Desktop.Resources;
using Lunar.Desktop.Shell;

namespace Lunar.Desktop.Features.Tray;

/// <summary>
/// What the floating tray shows (ADR-0049, FE-73, FE-74, FE-81): the clock, Wi-Fi, the battery, the use of this PC and running downloads, and the way to the
/// tray icons of other apps. Everything runs only between <see cref="Resume"/> and <see cref="Pause"/>. UI thread only.
/// </summary>
internal sealed class TrayViewModel : INotifyPropertyChanged, IDisposable
{
    private static readonly TimeSpan ProblemTime = TimeSpan.FromSeconds(6);

    private readonly SettingsService _settings;
    private readonly ILocaleClock _clock;
    private readonly IWifiService _wifi;
    private readonly IPowerSource _power;
    private readonly IPcLoadSource _load;
    private readonly IDownloadSource _downloads;
    private readonly TrayLoad _ram = new(Strings.Get("Tray.Ram"), () => Strings.Get("Tray.Memory"));
    private readonly TrayLoad _cpu = new(Strings.Get("Tray.Cpu"), () => Strings.Get("Tray.Processor"));
    private readonly TrayLoad _gpu = new(Strings.Get("Tray.Gpu"), () => Strings.Get("Tray.Graphics"));
    private readonly IShellPanels _panels;
    private readonly ISystemSettingsLauncher _windows;
    private readonly Func<bool> _openSystemPage;
    private readonly Action<Action> _post;
    private readonly IOneShotTimer _minute;
    private readonly IOneShotTimer _forget;
    private readonly CancellationTokenSource _lifetime = new();
    private IDisposable? _wifiChanges;
    private WifiState? _wifiState;
    private PowerReading? _battery;
    private DownloadReading _lastDownloads;
    private bool _running;
    private bool _reading;
    private (bool Browsers, bool Steam) _following;
    private bool _disposed;

    /// <param name="openSystemPage">Opens the page of the island with these things; false when there is no such page now.</param>
    /// <param name="power">Used by nobody else: it is started and stopped here.</param>
    public TrayViewModel(SettingsService settings, ILocaleClock clock, IWifiService wifi, IPowerSource power, IPcLoadSource load, IDownloadSource downloads, IShellPanels panels, ISystemSettingsLauncher windows,
        Func<bool> openSystemPage, Action<Action> post, IOneShotTimer minute, IOneShotTimer forget)
    {
        ArgumentNullException.ThrowIfNull(settings);
        ArgumentNullException.ThrowIfNull(clock);
        ArgumentNullException.ThrowIfNull(wifi);
        ArgumentNullException.ThrowIfNull(power);
        ArgumentNullException.ThrowIfNull(load);
        ArgumentNullException.ThrowIfNull(downloads);
        ArgumentNullException.ThrowIfNull(panels);
        ArgumentNullException.ThrowIfNull(windows);
        ArgumentNullException.ThrowIfNull(openSystemPage);
        ArgumentNullException.ThrowIfNull(post);
        ArgumentNullException.ThrowIfNull(minute);
        ArgumentNullException.ThrowIfNull(forget);
        _settings = settings;
        _clock = clock;
        _wifi = wifi;
        _power = power;
        _load = load;
        _downloads = downloads;
        _panels = panels;
        _windows = windows;
        _openSystemPage = openSystemPage;
        _post = post;
        _minute = minute;
        _forget = forget;
        ClockCommand = new RelayCommand(() => OpenPage(SettingsPage.DateAndTime));
        WifiCommand = new RelayCommand(() => OpenPage(SettingsPage.Wifi));
        BatteryCommand = new RelayCommand(() => Ask(ct => _windows.OpenAsync(SettingsPage.Power, ct), Strings.Get("Tray.ProblemSettings")));
        TrayIconsCommand = new RelayCommand(() => Ask(_panels.ToggleTrayIconsAsync, Strings.Get("Tray.ProblemIcons")));
        _settings.Changed += OnSettingsChanged;
    }

    public event PropertyChangedEventHandler? PropertyChanged;

    public ICommand ClockCommand { get; }

    public ICommand WifiCommand { get; }

    public ICommand BatteryCommand { get; }

    public ICommand TrayIconsCommand { get; }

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

    /// <summary>Memory, processor and graphics card.</summary>
    public IReadOnlyList<TrayLoad> Loads => [_ram, _cpu, _gpu];

    public bool ShowsLoads => _settings.Current.Tray.Usage;

    /// <summary>The bars for the browsers and for Steam; each is only there while something is downloaded.</summary>
    public IReadOnlyList<TrayDownload> Downloads { get; } = [new(Strings.Get("Tray.Browsers")), new(Strings.Get("Tray.Steam"))];

    /// <summary>Rings and bars do not move.</summary>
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
        FollowLoad();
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
        FollowLoad();
        FollowDownloads();
    }

    // Read only while the rings can be seen.
    private void FollowLoad()
    {
        var wanted = _running && ShowsLoads;
        if (wanted == _reading)
            return;
        _reading = wanted;
        if (wanted)
        {
            _load.Changed += OnLoad;
            _load.Start();
        }
        else
        {
            _load.Changed -= OnLoad;
            _load.Stop();
        }
    }

    private void OnLoad(PcLoad load) => _post(() =>
    {
        if (!_reading)
            return;
        _ram.Show(load.Memory);
        _cpu.Show(load.Processor);
        _gpu.Show(load.Graphics);
    });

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
    }

    private void OnSettingsChanged(object? sender, SettingsChangedEventArgs e)
    {
        if (e.Previous.Tray == e.Current.Tray)
            return;
        _post(() =>
        {
            if (_disposed)
                return;
            FollowLoad();
            FollowDownloads();
            Changed(nameof(ShowsLoads));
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
    }

    private void Tick()
    {
        if (!_running)
            return;
        var now = _clock.LocalNow;
        var culture = _clock.Culture;
        TimeText = ClockFormat.FormatTime(now, culture);
        DateText = ClockFormat.FormatShortDate(now, culture);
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
        Changed(nameof(HasWifi), nameof(IsWifiConnected), nameof(IsWifiOff), nameof(WifiName));
    }

    private void OnPower(PowerReading reading) => _post(() =>
    {
        if (!_running)
            return;
        _battery = reading;
        Changed(nameof(HasBattery), nameof(IsCharging), nameof(BatteryPercent), nameof(BatteryText), nameof(BatteryName));
    });

    // The page of the island when there is one, else the page of Windows.
    private void OpenPage(SettingsPage page)
    {
        if (!_openSystemPage())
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
