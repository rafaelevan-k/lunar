using System.ComponentModel;
using System.Windows;
using Lunar.Desktop.Accessibility;
using Lunar.Desktop.Features.MediaControls;
using Lunar.Desktop.Features.Pomodoro;
using Lunar.Desktop.Features.Recorder;
using Lunar.Desktop.Resources;

namespace Lunar.Desktop.Shell;

/// <summary>What can take the closed island's place for a moment, over its activity; a later one goes before an earlier one.</summary>
public enum IslandBanner
{
    /// <summary>A short notice (ADR-0038).</summary>
    Notice,

    /// <summary>Files are held over the island (ADR-0042).</summary>
    Drop
}

/// <summary>
/// Keeps the collapsed island showing the right thing (ADR-0024): it follows the recorder and the focus timer, sets the pill's width and hands the shell
/// the view to show. When the focus time runs out the eyes come back and celebrate. A screen reader hears the start, the pause and the end, never the
/// running time. Use on the UI thread.
/// </summary>
public sealed class IslandActivityController : IDisposable
{
    private readonly IslandViewModel _island;
    private readonly IslandShellView _shell;
    private readonly RecordsViewModel _records;
    private readonly FrameworkElement _recordingView;
    private readonly PomodoroPageViewModel _focus;
    private readonly FrameworkElement _focusView;
    private readonly MediaPillViewModel? _media;
    private readonly FrameworkElement? _mediaView;
    private IslandWindow? _window;
    private Lunar.Desktop.Features.Translate.TranslateCoordinator? _translate;
    private FrameworkElement? _translateView;
    private SecondActivityView? _second;
    private bool _musicColors = true;
    private readonly FrameworkElement?[] _banners = new FrameworkElement?[2];
    private bool _wasShown;
    private bool _wasPaused;
    private bool _focusWasActive;
    private bool _focusWasPaused;
    private bool _disposed;

    public IslandActivityController(
        IslandViewModel island,
        IslandShellView shell,
        RecordsViewModel records,
        FrameworkElement recordingView,
        PomodoroPageViewModel focus,
        FrameworkElement focusView,
        MediaPillViewModel? media = null,
        FrameworkElement? mediaView = null)
    {
        ArgumentNullException.ThrowIfNull(island);
        ArgumentNullException.ThrowIfNull(shell);
        ArgumentNullException.ThrowIfNull(records);
        ArgumentNullException.ThrowIfNull(recordingView);
        ArgumentNullException.ThrowIfNull(focus);
        ArgumentNullException.ThrowIfNull(focusView);
        _island = island;
        _shell = shell;
        _records = records;
        _recordingView = recordingView;
        _focus = focus;
        _focusView = focusView;
        if (media is not null && mediaView is not null)
        {
            _media = media;
            _mediaView = mediaView;
            _media.PropertyChanged += OnMediaChanged;
            _media.TrackStarted += OnTrackStarted;
            if (mediaView is MediaPillView pill)
                pill.TintChanged += OnTintChanged;
        }

        _island.PropertyChanged += OnIslandChanged;
        _wasShown = records.ShowsInIsland;
        _wasPaused = records.IsPaused;
        _focusWasActive = focus.IsActive;
        _focusWasPaused = focus.IsPaused;
        _records.PropertyChanged += OnRecordsChanged;
        _focus.PropertyChanged += OnFocusChanged;
        Update();
    }

    /// <summary>What the collapsed island shows now.</summary>
    public IslandActivity Current { get; private set; }

    /// <summary>The next running activity, shown in the circle beside the closed island (ADR-0037), or the eyes.</summary>
    public IslandActivity Second { get; private set; }

    /// <summary>A recording or a focus session started or ended (<see cref="Current"/> changed). The update prompt waits for these (FE-38).</summary>
    public event EventHandler? Changed;

    public void Dispose()
    {
        if (_disposed)
            return;
        _disposed = true;
        _records.PropertyChanged -= OnRecordsChanged;
        _focus.PropertyChanged -= OnFocusChanged;
        _island.PropertyChanged -= OnIslandChanged;
        if (_window is not null)
            _window.SizeChanged -= OnWindowSizeChanged;
        if (_translate is not null)
            _translate.PropertyChanged -= OnTranslateChanged;
        if (_media is not null)
        {
            _media.PropertyChanged -= OnMediaChanged;
            _media.TrackStarted -= OnTrackStarted;
            if (_mediaView is MediaPillView pill)
                pill.TintChanged -= OnTintChanged;
            _media.SetVisible(false);
        }

        _shell.SetIdleActivity(null);
    }

    private void OnRecordsChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(RecordsViewModel.ShowsInIsland) or nameof(RecordsViewModel.IsPaused) && !_disposed)
        {
            Update();
            AnnounceRecording();
        }
    }

    // The time itself is not followed here: the pill binds to it, and nothing about the island changes as it counts.
    private void OnFocusChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(PomodoroPageViewModel.IsActive) or nameof(PomodoroPageViewModel.IsPaused) or nameof(PomodoroPageViewModel.IsFinished) && !_disposed)
        {
            Update();
            FollowFocus();
        }
    }

    /// <summary>Adds the "Translating…" pill (ADR-0028 §12). Call once, on the UI thread.</summary>
    public void AttachTranslation(Lunar.Desktop.Features.Translate.TranslateCoordinator translate, FrameworkElement view)
    {
        ArgumentNullException.ThrowIfNull(translate);
        ArgumentNullException.ThrowIfNull(view);
        _translate = translate;
        _translateView = view;
        translate.PropertyChanged += OnTranslateChanged;
        Update();
    }

    /// <summary>The thin line around the pill follows the activity from now on (ADR-0033 §4). Call once, on the UI thread.</summary>
    public void AttachWindow(IslandWindow window)
    {
        ArgumentNullException.ThrowIfNull(window);
        _window = window;
        FollowLine();
        FollowMusic();
    }

    /// <summary>Files hover over the closed island (ADR-0042).</summary>
    public bool IsDropping => _banners[(int)IslandBanner.Drop] is not null;

    /// <summary>The setting appearance.musicColors: the open island takes the colour of the music (ADR-0044). Applied at once. UI thread only.</summary>
    public void SetMusicColors(bool on)
    {
        if (_disposed || _musicColors == on)
            return;
        _musicColors = on;
        FollowMusic();
    }

    /// <summary>Shows <paramref name="view"/> in the closed island over what runs, or takes it away (null). What runs goes on. UI thread only.</summary>
    public void SetBanner(IslandBanner banner, FrameworkElement? view)
    {
        if (_disposed || ReferenceEquals(_banners[(int)banner], view))
            return;
        _banners[(int)banner] = view;
        Update();
    }

    private FrameworkElement? Banner => _banners[(int)IslandBanner.Drop] ?? _banners[(int)IslandBanner.Notice];

    /// <summary>Adds the circle for a second activity (ADR-0037). A click runs <paramref name="open"/>. Call once, after <see cref="AttachWindow"/>, on the UI thread.</summary>
    public void AttachSecond(SecondActivityView second, Action<IslandActivity> open)
    {
        ArgumentNullException.ThrowIfNull(second);
        ArgumentNullException.ThrowIfNull(open);
        _second = second;
        second.Command = new RelayCommand(() =>
        {
            if (second.Activity != IslandActivity.Eyes)
                open(second.Activity);
        });
        // It stands beside the shell, not in it, so it follows the shell's reduced motion by a binding.
        System.Windows.Data.BindingOperations.SetBinding(second, Behaviors.Motion.ReduceMotionProperty,
            new System.Windows.Data.Binding { Source = _shell, Path = new PropertyPath(Behaviors.Motion.ReduceMotionProperty) });
        if (_window is not null)
        {
            _window.AttachSecond(second);
            _window.SizeChanged += OnWindowSizeChanged; // another display can have more or less room
        }

        FollowSecond();
    }

    private void OnWindowSizeChanged(object sender, SizeChangedEventArgs e)
    {
        if (!_disposed)
            FollowSecond();
    }

    // Only beside the closed island, and only when the display has room for it.
    private void FollowSecond()
    {
        if (_second is null)
            return;
        var show = _island.State == IslandVisualState.Idle && _window?.HasRoomForSecond(_island.IdleWidth, _island.IdleHeight) == true;
        _second.Width = _second.Height = _island.IdleHeight;
        _second.Show(show ? Second : IslandActivity.Eyes);
        FollowLine();
    }

    private void OnTintChanged(object? sender, EventArgs e)
    {
        if (_disposed)
            return;
        FollowLine();
        FollowMusic();
    }

    private void FollowLine() => _window?.SetLine(Current, (_mediaView as MediaPillView)?.Tint);

    // Also while another activity has the pill. ShowsInIsland stays true for 3 seconds after the music stops; with the media pill switched off it is never
    // true, so then only playing itself counts.
    private void FollowMusic() =>
        _window?.SetMusic(_musicColors && _media is { } media && (media.ShowsInIsland || media.IsPlaying) ? (_mediaView as MediaPillView)?.Tint : null);

    private void OnTranslateChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(Lunar.Desktop.Features.Translate.TranslateCoordinator.ShowsInIsland) && !_disposed)
            Update();
    }

    private void OnMediaChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (_disposed)
            return;
        if (e.PropertyName == nameof(MediaPillViewModel.ShowsInIsland))
            Update();
        else if (e.PropertyName == nameof(MediaPillViewModel.IsPlaying))
            FollowMusic();
    }

    private void OnIslandChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (_disposed)
            return;
        if (e.PropertyName == nameof(IslandViewModel.State))
        {
            FollowMediaVisibility();
            FollowSecond();
        }
        else if (e.PropertyName == nameof(IslandViewModel.Style))
            Update(); // the same activity is wider in the Notch
    }

    // Once per track, and only while the media pill is the one on screen; a screen reader never hears every bar.
    private void OnTrackStarted(object? sender, EventArgs e)
    {
        if (!_disposed && Current == IslandActivity.MediaPlaying && _island.State == IslandVisualState.Idle && _media is not null)
            LiveAnnouncer.Announce(_shell, _media.AccessibleName, "Lunar.Media");
    }

    /// <summary>The sound bars run only while the media pill is really on screen (ADR-0026 §11).</summary>
    private void FollowMediaVisibility() =>
        _media?.SetVisible(Current == IslandActivity.MediaPlaying && Banner is null && _island.State == IslandVisualState.Idle);

    private void Update()
    {
        var previous = Current;
        Current = IslandActivitySelector.Choose(_records.ShowsInIsland, _translate?.ShowsInIsland == true, _focus.IsActive, _media?.ShowsInIsland == true);
        _island.IdleWidth = Banner is null ? IslandLayout.IdleWidthFor(Current, _island.Style) : IslandLayout.BannerWidthFor(Current, _island.Style);
        (_mediaView as MediaPillView)?.SetStyle(_island.Style);
        Second = IslandActivitySelector.ChooseSecond(_records.ShowsInIsland, _translate?.ShowsInIsland == true, _focus.IsActive, _media?.ShowsInIsland == true);
        FollowLine();
        FollowMusic();
        FollowSecond();
        _shell.SetIdleActivity(Banner ?? Current switch
        {
            IslandActivity.Recording => _recordingView,
            IslandActivity.FocusCountdown => _focusView,
            IslandActivity.MediaPlaying => _mediaView,
            IslandActivity.Translating => _translateView,
            _ => null
        });
        FollowMediaVisibility();
        if (Current != previous)
            Changed?.Invoke(this, EventArgs.Empty);
    }

    private void AnnounceRecording()
    {
        var shown = _records.ShowsInIsland;
        var paused = _records.IsPaused;
        string? words = null;
        if (shown && !_wasShown)
            words = Strings.Get("Records.AnnounceStarted");
        else if (!shown && _wasShown)
            words = Strings.Get("Records.AnnounceEnded");
        else if (shown && paused != _wasPaused)
            words = paused ? Strings.Get("Records.AnnouncePaused") : Strings.Get("Records.AnnounceResumed");
        _wasShown = shown;
        _wasPaused = paused;
        if (words is not null)
            LiveAnnouncer.Announce(_shell, words, "Lunar.Recording");
    }

    private void FollowFocus()
    {
        var active = _focus.IsActive;
        var paused = _focus.IsPaused;
        string? words = null;
        if (active && !_focusWasActive)
        {
            words = Strings.Get("Pomodoro.AnnounceStarted");
        }
        else if (!active && _focusWasActive)
        {
            if (_focus.IsFinished)
            {
                words = Strings.Get("Pomodoro.AnnounceFinished");
                _shell.Celebrate(); // the eyes are back by now, so they smile
            }
            else
            {
                words = Strings.Get("Pomodoro.AnnounceStopped");
            }
        }
        else if (active && paused != _focusWasPaused)
        {
            words = paused ? Strings.Get("Pomodoro.AnnouncePaused") : Strings.Get("Pomodoro.AnnounceResumed");
        }

        _focusWasActive = active;
        _focusWasPaused = paused;
        if (words is not null)
            LiveAnnouncer.Announce(_shell, words, "Lunar.Focus");
    }
}
