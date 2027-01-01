using System.ComponentModel;
using Lunar.Application.Abstractions.System;
using Lunar.Application.Notices;
using Lunar.Application.Settings;
using Lunar.Application.System.Models;
using Lunar.Desktop.Accessibility;
using Lunar.Desktop.Features.Converter;
using Lunar.Desktop.Navigation;

namespace Lunar.Desktop.Shell;

/// <summary>
/// Short notices in the closed island (ADR-0038): one takes its place for 2.5 seconds, then what was there comes back. Nothing is shown over an open,
/// moving or hidden island, a recording or a translation, and what cannot be shown is dropped. A newer notice replaces the one shown, except that a level
/// never covers another kind. With the setting off nothing listens. UI thread only; the sources are marshalled through <c>post</c>.
/// </summary>
internal sealed class IslandNotices : IDisposable
{
    internal static readonly TimeSpan ShownFor = TimeSpan.FromSeconds(2.5);

    private readonly IslandViewModel _island;
    private readonly IslandActivityController _activity;
    private readonly IslandShellView _shell;
    private readonly PageNavigationViewModel _navigation;
    private readonly NoticeMonitor _monitor;
    private readonly ConverterQueueViewModel _conversions;
    private readonly IVolumeService _volume;
    private readonly IBrightnessService _brightness;
    private readonly SettingsService _settings;
    private readonly Func<bool> _isHidden;
    private readonly IOneShotTimer _timer;
    private readonly Action<Action> _post;
    private readonly NoticePillView _view = new();
    private CancellationTokenSource? _levels;
    private IDisposable? _volumeChanges;
    private (int Percent, bool Muted)? _lastVolume;
    private int _brightnessRead;
    private bool _disposed;

    /// <param name="isHidden">The island is not on screen (full screen, Duplicate mode).</param>
    public IslandNotices(
        IslandViewModel island,
        IslandActivityController activity,
        IslandShellView shell,
        PageNavigationViewModel navigation,
        NoticeMonitor monitor,
        ConverterQueueViewModel conversions,
        IVolumeService volume,
        IBrightnessService brightness,
        SettingsService settings,
        Func<bool> isHidden,
        IOneShotTimer timer,
        Action<Action> post)
    {
        ArgumentNullException.ThrowIfNull(island);
        ArgumentNullException.ThrowIfNull(activity);
        ArgumentNullException.ThrowIfNull(shell);
        ArgumentNullException.ThrowIfNull(navigation);
        ArgumentNullException.ThrowIfNull(monitor);
        ArgumentNullException.ThrowIfNull(conversions);
        ArgumentNullException.ThrowIfNull(volume);
        ArgumentNullException.ThrowIfNull(brightness);
        ArgumentNullException.ThrowIfNull(settings);
        ArgumentNullException.ThrowIfNull(isHidden);
        ArgumentNullException.ThrowIfNull(timer);
        ArgumentNullException.ThrowIfNull(post);
        _island = island;
        _activity = activity;
        _shell = shell;
        _navigation = navigation;
        _monitor = monitor;
        _conversions = conversions;
        _volume = volume;
        _brightness = brightness;
        _settings = settings;
        _isHidden = isHidden;
        _timer = timer;
        _post = post;
        _view.Command = new RelayCommand(Open);
        _island.PropertyChanged += OnIslandChanged;
        _activity.Changed += OnActivityChanged;
        _monitor.Raised += OnRaised;
        _conversions.BatchFinished += OnConversions;
        _settings.Changed += OnSettingsChanged;
        Listen();
    }

    /// <summary>The notice on screen, or null.</summary>
    internal Notice? Shown { get; private set; }

    public void Dispose()
    {
        if (_disposed)
            return;
        _disposed = true;
        _island.PropertyChanged -= OnIslandChanged;
        _activity.Changed -= OnActivityChanged;
        _monitor.Raised -= OnRaised;
        _conversions.BatchFinished -= OnConversions;
        _settings.Changed -= OnSettingsChanged;
        _monitor.SetEnabled(false);
        FollowLevels(false);
        _timer.Dispose();
        _activity.SetBanner(IslandBanner.Notice, null);
    }

    private bool HasRoom => _island.State == IslandVisualState.Idle && !_isHidden() && _activity.Current is not (IslandActivity.Recording or IslandActivity.Translating);

    private static bool IsLevel(Notice notice) => notice.Kind is NoticeKind.Volume or NoticeKind.Brightness;

    internal void Show(Notice notice)
    {
        if (_disposed || !_settings.Current.Notices.Enabled)
            return;
        if (!HasRoom || (IsLevel(notice) && Shown is { } shown && !IsLevel(shown)))
        {
            _monitor.NotShown(notice);
            return;
        }

        Shown = notice;
        var message = NoticeText.For(notice);
        _view.Show(message);
        _activity.SetBanner(IslandBanner.Notice, _view);
        _timer.Schedule(ShownFor, End);
        if (!IsLevel(notice)) // Windows says those itself
            LiveAnnouncer.Announce(_shell, message.Spoken, "Lunar.Notice");
    }

    private void End()
    {
        if (Shown is null)
            return;
        Shown = null;
        _timer.Cancel();
        _activity.SetBanner(IslandBanner.Notice, null);
    }

    // A click opens the page it belongs to; with that page hidden, the page used last.
    private void Open()
    {
        if (Shown is not { } notice || _island.State != IslandVisualState.Idle)
            return;
        End();
        _navigation.GoTo(notice.Kind is NoticeKind.ConversionFinished or NoticeKind.ConversionFailed ? IslandPage.Converter : IslandPage.System);
        _island.Toggle();
    }

    private void OnIslandChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(IslandViewModel.State) && _island.State != IslandVisualState.Idle)
            End();
    }

    private void OnActivityChanged(object? sender, EventArgs e)
    {
        if (!HasRoom)
            End(); // its buttons must be reachable
    }

    private void OnRaised(Notice notice) => _post(() => Show(notice));

    private void OnConversions(object? sender, ConversionBatch batch) =>
        Show(batch.Failed > 0 ? new Notice(NoticeKind.ConversionFailed, Count: batch.Failed) : new Notice(NoticeKind.ConversionFinished, Count: batch.Succeeded));

    private void OnSettingsChanged(object? sender, SettingsChangedEventArgs e)
    {
        if (e.Previous.Notices != e.Current.Notices)
            _post(Listen);
    }

    private void Listen()
    {
        if (_disposed)
            return;
        var notices = _settings.Current.Notices;
        _monitor.SetEnabled(notices.Enabled);
        FollowLevels(notices is { Enabled: true, Levels: true });
        if (!notices.Enabled)
            End();
    }

    // ---- levels ----------------------------------------------------------------------------------------------------------

    private void FollowLevels(bool on)
    {
        if (on == (_levels is not null))
            return;
        if (!on)
        {
            _brightness.Changed -= OnBrightness;
            _volumeChanges?.Dispose();
            _volumeChanges = null;
            _levels!.Cancel();
            _levels.Dispose();
            _levels = null;
            return;
        }

        _levels = new CancellationTokenSource();
        _lastVolume = null;
        _volumeChanges = _volume.Changes.Subscribe(new VolumeWatcher(this));
        _brightness.Changed += OnBrightness;
        _ = ReadVolumeAsync(_levels.Token); // what it is now is no news
    }

    private async Task ReadVolumeAsync(CancellationToken ct)
    {
        var read = await _volume.GetAsync(ct).ConfigureAwait(false);
        if (read.IsSuccess)
            _post(() => _lastVolume ??= Of(read.Value));
    }

    private static (int Percent, bool Muted) Of(VolumeState state) => ((int)Math.Round(state.Scalar * 100), state.IsMuted);

    private void OnVolume(VolumeState state)
    {
        if (_levels is null || state.Capability != CapabilityStatus.Supported)
            return;
        var now = Of(state);
        var last = _lastVolume;
        _lastVolume = now;
        if (last != now)
            Show(new Notice(NoticeKind.Volume, now.Percent, Muted: now.Muted));
    }

    // Raised on a background thread, several times while a key is held: only the newest reading is shown.
    private void OnBrightness(string display) => _post(() =>
    {
        if (_levels is { } levels && HasRoom)
            _ = ReadBrightnessAsync(display, ++_brightnessRead, levels.Token);
    });

    private async Task ReadBrightnessAsync(string display, int version, CancellationToken ct)
    {
        var read = await _brightness.GetAsync(display, ct).ConfigureAwait(false);
        if (read.IsFailure || read.Value.Capability != CapabilityStatus.Supported)
            return;
        _post(() =>
        {
            if (_levels is not null && version == _brightnessRead)
                Show(new Notice(NoticeKind.Brightness, read.Value.Percent));
        });
    }

    private sealed class VolumeWatcher(IslandNotices owner) : IObserver<VolumeState>
    {
        public void OnNext(VolumeState value) => owner._post(() => owner.OnVolume(value));

        public void OnCompleted()
        {
        }

        public void OnError(Exception error)
        {
        }
    }
}
