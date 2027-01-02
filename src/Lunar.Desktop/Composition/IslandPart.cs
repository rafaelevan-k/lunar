using System.Windows;
using System.Windows.Threading;
using Lunar.Application.Abstractions.Audio;
using Lunar.Application.Abstractions.Conversion;
using Lunar.Application.Abstractions.Diagnostics;
using Lunar.Application.Abstractions.Settings;
using Lunar.Application.Abstractions.Shell;
using Lunar.Application.Abstractions.System;
using Lunar.Application.Abstractions.Usage;
using Lunar.Application.Conversion.UseCases;
using Lunar.Application.Media.UseCases;
using Lunar.Application.Notes;
using Lunar.Application.Settings;
using Lunar.Application.Settings.Models;
using Lunar.Application.Shell.Models;
using Lunar.Application.System.UseCases;
using Lunar.Application.Usage;
using Lunar.Conversion.Pipeline;
using Lunar.Desktop.Features.Converter;
using Lunar.Desktop.Features.Eyes;
using Lunar.Desktop.Features.Introduction;
using Lunar.Desktop.Features.MediaControls;
using Lunar.Desktop.Features.Notes;
using Lunar.Desktop.Features.Settings;
using Lunar.Desktop.Features.SystemControls;
using Lunar.Desktop.Features.Usage;
using Lunar.Desktop.Glass;
using Lunar.Desktop.Navigation;
using Lunar.Desktop.Resources;
using Lunar.Desktop.Shell;
using Lunar.Desktop.Themes;
using Lunar.Domain.Shared;
using Lunar.Infrastructure.Startup;
using Microsoft.Extensions.DependencyInjection;

namespace Lunar.Desktop.Composition;

/// <summary>What the rest of Lunar hears from the island, and asks of it. All on the UI thread.</summary>
internal sealed record IslandHost
{
    /// <summary>The island opened, closed or is on its way.</summary>
    public required Action Moved { get; init; }

    /// <summary>What the closed island shows changed, or whether it may be on the screen.</summary>
    public required Action Changed { get; init; }

    /// <summary>The user closed the window itself, as with Alt+F4.</summary>
    public required Action WindowClosed { get; init; }

    /// <summary>Opens Settings at a category.</summary>
    public required Action<SettingsCategory> OpenSettings { get; init; }
}

/// <summary>
/// The island from its switch to its last trace (ADR-0049, FE-79): its window, its pages and all that works for them, with a container of its own. While the
/// island is off none of it exists. What other parts of Lunar use too (settings, theme, displays) comes from outside and stays. UI thread only.
/// </summary>
internal sealed class IslandPart : IIslandRun
{
    private readonly CancellationTokenSource _lifetime = new();
    private readonly ServiceProvider _services;
    private readonly SettingsService _settings;
    private readonly IDiagnosticLog _log;
    private readonly IslandHost _host;
    private readonly Action<Action> _post;
    private readonly GlassPolicy _glass;
    private readonly IslandViewModel _viewModel;
    private readonly IslandWindow _window;
    private readonly IslandPositionController _position;
    private readonly EyeAnimationController _eyes;
    private readonly IslandTransitionController _transition;
    private readonly IslandShellView _shell;
    private readonly SystemPageViewModel _system;
    private readonly BrightnessWriter _brightnessWriter;
    private readonly BrightnessCardViewModel _brightness;
    private readonly BrightnessLifetime _brightnessLifetime;
    private readonly ClockLifetime _clockLifetime;
    private readonly MediaPageViewModel _media;
    private readonly MediaLifetime _mediaLifetime;
    private readonly ConverterPageViewModel _converter;
    private readonly ConverterGuardLink _converterGuards;
    private readonly PillDrop _pillDrop;
    private readonly IslandNotices _notices;
    private readonly LyricsViewModel _lyrics;
    private readonly LyricsLifetime _lyricsLifetime;
    private readonly IslandNotifications _notifications;
    private readonly Lunar.Application.Notifications.BannerHold _bannerHold;
    private readonly PageNavigationViewModel _navigation;
    private readonly Lunar.Desktop.Features.Recorder.RecordsGuardLink _recordsGuards;
    private readonly OutsideClickController _outsideClicks;
    private readonly ConverterQueueViewModel _converterQueue;
    private readonly ConverterBusyLink _converterBusy;
    private readonly NotesPageViewModel _notes;
    private readonly Lunar.Desktop.Features.Recorder.RecordsViewModel _records;
    private readonly IslandActivityController _activity;
    private readonly ActivityCards _activityCards;
    private readonly Lunar.Desktop.Features.MediaControls.MediaPillViewModel _mediaPill;
    private readonly IslandOpener _opener;
    private readonly Lunar.Application.Focus.PomodoroService _pomodoro;
    private readonly Lunar.Desktop.Features.Pomodoro.PomodoroPageViewModel _pomodoroPage;
    private readonly Lunar.Application.Recording.RecordingService _recording;
    private readonly NotesLifetime _notesLifetime;
    private readonly UsagePageViewModel _usage;
    private readonly UsageLifetime _usageLifetime;
    private readonly UsageResetNotifier _resetToasts;
    private readonly ResetToastPresenter _toastPresenter;
    private readonly DuplicateDisplayHider _duplicates;
    private readonly IslandVisibility _visibility;
    private readonly FullscreenHider _fullscreen;
    private readonly List<FrameworkElement> _views = []; // every view that has a model of its own
    private IslandStyle? _pendingStyle;
    private bool _leaving;
    private bool _gone;

    /// <param name="shared">The services of the whole of Lunar.</param>
    public IslandPart(IServiceProvider shared, GlassPolicy glass, CaptureExclusionGuard capture, Lunar.Desktop.Features.Translate.TranslateCoordinator translate,
        IslandHost host, Action<Action> post)
    {
        ArgumentNullException.ThrowIfNull(shared);
        ArgumentNullException.ThrowIfNull(glass);
        ArgumentNullException.ThrowIfNull(capture);
        ArgumentNullException.ThrowIfNull(translate);
        ArgumentNullException.ThrowIfNull(host);
        ArgumentNullException.ThrowIfNull(post);
        _services = ServiceRegistration.BuildIslandServices(shared);
        _settings = _services.GetRequiredService<SettingsService>();
        _log = _services.GetRequiredService<IDiagnosticLog>();
        _glass = glass;
        _host = host;
        _post = post;
        var settings = _settings.Current;

        var viewModel = _viewModel = _services.GetRequiredService<IslandViewModel>();
        var eyesView = new EyesView();
        // Interface motion (slides, fades, confetti) is off when the Lunar setting says so or Windows has "Show animations" off; the eyes
        // also stop when idle eye animation is disabled. The same rule is applied again whenever the setting changes (SettingsApplier).
        var motionOff = MotionPolicy.InterfaceMotionOff(settings.Appearance, SystemParameters.ClientAreaAnimation);
        _eyes = new EyeAnimationController(new DispatcherOneShotTimer(), SystemRandomSource.Instance, TimeProvider.System)
        {
            ReduceMotion = MotionPolicy.EyeMotionOff(settings.Appearance, SystemParameters.ClientAreaAnimation)
        };
        eyesView.Attach(_eyes);
        _eyes.Start();
        // Clicking the eyes toggles the island; the state machine decides and IslandTransitionController animates it.
        eyesView.ClickCommand = viewModel.ToggleCommand;
        var navigation = _navigation = new PageNavigationViewModel([Strings.Get("Nav.System"), Strings.Get("Nav.Media"), Strings.Get("Nav.Pomodoro"), Strings.Get("Nav.Converter"), Strings.Get("Nav.Notes"), Strings.Get("Nav.Usage")]);
        // Six pages: Pomodoro sits between Media and Converter (ADR-0023), Notes between Converter and Usage (ADR-0020).
        // Brightness of the display the island is on (FE-32, ADR-0021); the display is the one the position controller placed the island on.
        var brightnessService = _services.GetRequiredService<IBrightnessService>();
        _brightnessWriter = new BrightnessWriter(brightnessService);
        _brightness = new BrightnessCardViewModel(
            brightnessService,
            _brightnessWriter,
            () => _position?.CurrentDisplayId,
            _services.GetRequiredService<ISystemSettingsLauncher>(),
            _post,
            new DispatcherOneShotTimer(),
            TimeProvider.System,
            _log);
        _system = new SystemPageViewModel(
            _services.GetRequiredService<IVolumeService>(),
            _services.GetRequiredService<IWifiService>(),
            _services.GetRequiredService<IBluetoothService>(),
            _services.GetRequiredService<ILocaleClock>(),
            _services.GetRequiredService<ISystemSettingsLauncher>(),
            _post,
            _log)
        {
            Brightness = _brightness,
            TranslateCommand = translate.TranslateCommand
        };
        _media = new MediaPageViewModel(
            _services.GetRequiredService<MediaSessionTracker>(),
            _services.GetRequiredService<MediaTransport>(),
            _services.GetRequiredService<SeekMedia>(),
            _post,
            _log);
        // ADR-0046: nothing is looked up before the user opens the lyrics.
        _lyrics = new LyricsViewModel(_media, _services.GetRequiredService<Lunar.Application.Lyrics.LyricsService>(), "LRCLIB (lrclib.net)", _post, _log);
        _media.UseLyrics(_lyrics);
        _converterQueue = new ConverterQueueViewModel(
            _services.GetRequiredService<StartConversion>(),
            _services.GetRequiredService<IConversionQueue>(),
            _services.GetRequiredService<IOutputRevealer>(),
            _post,
            _log);
        _converter = new ConverterPageViewModel(
            _services.GetRequiredService<IConversionPlanner>(),
            _services.GetRequiredService<IRendererAvailability>(),
            _services.GetRequiredService<IFilePicker>(),
            _services.GetRequiredService<IFolderPicker>(),
            _converterQueue,
            _post,
            _log);
        var pages = IslandShellView.CreatePlaceholderPages(navigation.Titles).ToList();
        pages[(int)IslandPage.System] = new SystemPage { DataContext = _system };
        pages[(int)IslandPage.Media] = new MediaPage { DataContext = _media };
        _pomodoroPage = new Lunar.Desktop.Features.Pomodoro.PomodoroPageViewModel(
            _services.GetRequiredService<Lunar.Application.Focus.PomodoroService>(),
            _services.GetRequiredService<ISystemSettingsLauncher>(),
            _post,
            TimeProvider.System,
            _log);
        pages[(int)IslandPage.Pomodoro] = new Lunar.Desktop.Features.Pomodoro.PomodoroPage { DataContext = _pomodoroPage };
        pages[(int)IslandPage.Converter] = new ConverterPage { DataContext = _converter };
        _usage = new UsagePageViewModel(
            _services.GetRequiredService<UsageMonitor>(),
            _settings,
            _post,
            _log);
        _notes = new NotesPageViewModel(
            _services.GetRequiredService<NotesService>(),
            _post,
            new DispatcherOneShotTimer(),
            new DispatcherOneShotTimer(),
            TimeProvider.System,
            _log);
        _records = new Lunar.Desktop.Features.Recorder.RecordsViewModel(
            _services.GetRequiredService<Lunar.Application.Recording.RecordingService>(),
            _services.GetRequiredService<IFolderPicker>(),
            _services.GetRequiredService<IOutputRevealer>(),
            _services.GetRequiredService<ISystemSettingsLauncher>(),
            _post,
            TimeProvider.System,
            _log);
        var notesHost = new NotesHostViewModel(_notes, _records, _lifetime.Token);
        pages[(int)IslandPage.Notes] = new NotesHostPage { DataContext = notesHost };
        pages[(int)IslandPage.Usage] = new UsagePage { DataContext = _usage };
        var swiper = new SwiperView();
        swiper.Initialize(navigation, pages, motionOff);
        navigation.Arrange(Lunar.Application.Shell.PageLayout.Parse(settings.Island.Pages, settings.Island.HiddenPages)); // ADR-0041
        _shell = new IslandShellView(eyesView, swiper, viewModel, motionOff);
        // A finished conversion makes the eyes smile and, while the island is open, throws a little confetti.
        _converterQueue.JobSucceeded += (_, _) => _shell?.Celebrate();
        // A click on the pill opens the small card of what it shows, or its page (ADR-0032 §6, ADR-0036).
        _activityCards = new ActivityCards(viewModel, _records, _pomodoroPage, _media);
        var activityPages = new ActivityPages(viewModel, navigation, notesHost,
            activity => _settings.Current.Island.ActivityCard && _activityCards?.CanShow(activity) == true);
        var allPages = new RelayCommand(() => viewModel.ShowPages());
        var notificationCard = new Lunar.Desktop.Features.Notifications.NotificationCard();
        var cards = new Dictionary<IslandActivity, FrameworkElement>
        {
            [IslandActivity.Notification] = notificationCard,
            [IslandActivity.MediaPlaying] = new Lunar.Desktop.Features.Cards.MediaCard { DataContext = _media, AllPagesCommand = allPages },
            [IslandActivity.FocusCountdown] = new Lunar.Desktop.Features.Cards.FocusCard { DataContext = _pomodoroPage, AllPagesCommand = allPages },
            [IslandActivity.Recording] = new Lunar.Desktop.Features.Cards.RecordingCard { DataContext = _records, AllPagesCommand = allPages }
        };
        _shell.SetCards(cards);
        var recordingPill = new Lunar.Desktop.Features.Recorder.RecordingPillView { DataContext = _records, ExpandCommand = activityPages.CommandFor(IslandActivity.Recording) };
        var focusPill = new Lunar.Desktop.Features.Pomodoro.FocusPillView { DataContext = _pomodoroPage, ExpandCommand = activityPages.CommandFor(IslandActivity.FocusCountdown) };
        var mediaPill = new Lunar.Desktop.Features.MediaControls.MediaPillView { ExpandCommand = activityPages.CommandFor(IslandActivity.MediaPlaying) };
        _views.AddRange([.. pages, .. cards.Values, recordingPill, focusPill, mediaPill]);
        _activity = new IslandActivityController(
            viewModel,
            _shell,
            _records,
            recordingPill,
            _pomodoroPage,
            focusPill,
            _mediaPill = new Lunar.Desktop.Features.MediaControls.MediaPillViewModel(
                _media,
                _services.GetRequiredService<Lunar.Application.Abstractions.Audio.IPlaybackLevelSource>(),
                _settings,
                new DispatcherOneShotTimer(),
                _post,
                _log),
            mediaPill);
        mediaPill.DataContext = _mediaPill;
        _activity.AttachTranslation(translate, new Lunar.Desktop.Features.Translate.TranslatingPillView(translate.CancelCommand));
        _window = new IslandWindow { DataContext = viewModel, ViewContent = _shell };
        capture.Attach(_window); // excluded when its handle is created, before it is first shown
        _window.Closed += OnWindowClosed;
        _position = new IslandPositionController(_window, viewModel, _services.GetRequiredService<IWindowEnvironment>(), _log, settings.Island);
        _transition = new IslandTransitionController(_window, viewModel, motionOff);
        // ADR-0027: the outline before the first placement, so the Notch is never seen floating; it follows the setting and High Contrast after that.
        _window.IslandPalette = IslandPalette.Load;
        _window.Backdrop = _services.GetRequiredService<IScreenBackdrop>();
        IslandStyleApplier.Apply(settings.Appearance.IslandStyle, viewModel, _shell, _window, _position, place: false);
        ApplySurface(settings.Appearance); // FE-78
        _glass.Changed += OnGlassChanged;
        _shell.SetEyes(settings.Appearance.Eyes); // ADR-0043
        _activity.AttachWindow(_window); // the line around the Pill follows the activity (ADR-0033)
        _activity.SetMusicColors(settings.Appearance.MusicColors); // and the open island takes the colour of the music (ADR-0044)
        _activity.AttachSecond(new SecondActivityView(_mediaPill, _pomodoroPage), activityPages.Open); // a second activity beside the pill (ADR-0037)
        _pillDrop = new PillDrop(_window.PillElement, viewModel, _activity, navigation, _converter, new DispatcherOneShotTimer()); // ADR-0042
        _settings.Changed += OnSettingsChanged;
        SystemParameters.StaticPropertyChanged += OnSystemParameterChanged;
        _position.Start(); // placed before it is shown; a listener failure is logged inside and the window stays placed
        // ADR-0029: decided before the first show, so a duplicated projector never sees the island, not even for a moment.
        _visibility = new IslandVisibility(new IslandWindowVisibility(_window, viewModel)); // the one owner of the reasons to hide (ADR-0031)
        _visibility.Follow(viewModel);
        // ADR-0038: short notices in the closed island, never while it is off the screen.
        _notices = new IslandNotices(viewModel, _activity, _shell, navigation, _services.GetRequiredService<Lunar.Application.Notices.NoticeMonitor>(), _converterQueue,
            _services.GetRequiredService<IVolumeService>(), _services.GetRequiredService<IBrightnessService>(), _settings, () => _visibility.IsHidden, new DispatcherOneShotTimer(), _post);
        // ADR-0045: Windows' notifications, one after the other, in the same island.
        _bannerHold = _services.GetRequiredService<Lunar.Application.Notifications.BannerHold>();
        var notificationSound = _services.GetRequiredService<INotificationSound>();
        var appLauncher = _services.GetRequiredService<IAppLauncher>();
        _notifications = new IslandNotifications(viewModel, _activity, _shell, notificationCard,
            _services.GetRequiredService<INotificationFeed>(), new Lunar.Application.Notifications.NotificationQueue(TimeProvider.System), _settings,
            _bannerHold.WantsSilenceAsync, notificationSound.Play, app => appLauncher.Open(app),
            () => _visibility?.HasReason == true, () => _activity?.IsDropping == true, new DispatcherOneShotTimer(), TimeProvider.System, _post);
        _opener = new IslandOpener(viewModel, _visibility, new IslandWindowKeyboard(_window, _shell), _services.GetRequiredService<IForegroundReturn>());
        _duplicates = new DuplicateDisplayHider(
            _services.GetRequiredService<IDisplayDuplication>(),
            _services.GetRequiredService<IWindowEnvironment>(),
            _settings,
            _visibility.For(HideReason.Duplicated),
            _post,
            _log);
        _duplicates.Start();
        _visibility.Set(HideReason.Duplicated, _duplicates.IsHidden);
        // ADR-0031: and a film or a slide show that already fills the display is not covered either.
        _fullscreen = new FullscreenHider(
            _services.GetRequiredService<IFullscreenMonitor>(),
            _services.GetRequiredService<IWindowEnvironment>(),
            _settings,
            () => _position?.CurrentDisplayId,
            _visibility,
            new DispatcherOneShotTimer(),
            _post,
            _log);
        _fullscreen.Start();
        _visibility.Start();

        // The clock starts and stops with the island.
        _clockLifetime = new ClockLifetime(viewModel, _system);
        _brightnessLifetime = new BrightnessLifetime(viewModel, navigation, _brightness);
        _mediaLifetime = new MediaLifetime(viewModel, _media);
        _lyricsLifetime = new LyricsLifetime(viewModel, navigation, _lyrics);
        _usageLifetime = new UsageLifetime(viewModel, _usage);
        _notesLifetime = new NotesLifetime(viewModel, _notes); // the open note is saved when the island collapses
        // A limit that resets gets a small pop-up at the bottom right; Escape in the island closes it (it never takes focus itself).
        // No pop-up of our own during a focus session (ADR-0023), nor while the screen is duplicated or an app is full screen (ADR-0029, ADR-0031).
        _pomodoro = _services.GetRequiredService<Lunar.Application.Focus.PomodoroService>();
        _resetToasts = new UsageResetNotifier(
            _services.GetRequiredService<UsageMonitor>(),
            _toastPresenter = new ResetToastPresenter(_services.GetRequiredService<IWindowEnvironment>(), settings.Island, motionOff, _log, capture),
            new DispatcherOneShotTimer(),
            new DispatcherOneShotTimer(),
            _post,
            () => _pomodoro?.IsSessionActive == true || _visibility?.HasReason == true);
        _window.PreviewKeyDown += OnIslandPreviewKeyDown;
        // What keeps the island open comes from several places; each reports for itself (ADR-0030).
        var guards = new Lunar.Application.Shell.IslandGuardSet(viewModel.SetGuards);
        _converterGuards = new ConverterGuardLink(guards, _converter);
        _recordsGuards = new Lunar.Desktop.Features.Recorder.RecordsGuardLink(guards, _records);
        _outsideClicks = new OutsideClickController(_window, viewModel, _services.GetRequiredService<IPointerClickWatcher>(), _settings,
            guards, new DispatcherOneShotTimer(), _post);
        _converterBusy = new ConverterBusyLink(viewModel, _converterQueue);
        _recording = _services.GetRequiredService<Lunar.Application.Recording.RecordingService>();
        _converter.SetDefaultOutputFolder(settings.Conversion.OutputDirectory);
        viewModel.PropertyChanged += OnIslandChanged;
        _activity.Changed += OnActivityChanged;
        _visibility.Changed += OnVisibilityChanged;
    }

    /// <summary>The island is off the screen because Windows duplicates it, or because an app is full screen.</summary>
    internal bool Hides(HideReason reason) => _visibility.Has(reason);

    /// <summary>A recording or a focus session shows, or the island may not be on the screen: nothing else of Lunar should come up now.</summary>
    internal bool IsBusy => _activity.Current is IslandActivity.Recording or IslandActivity.FocusCountdown || _visibility.HasReason;

    public Task InitializeAsync() => Task.WhenAll(
        _system.InitializeAsync(_lifetime.Token),
        _brightness.InitializeAsync(_lifetime.Token),
        _media.InitializeAsync(_lifetime.Token),
        _usage.InitializeAsync(_lifetime.Token),
        _notes.InitializeAsync(_lifetime.Token),
        _recording.RecoverAsync(_lifetime.Token),
        RecoverDoNotDisturbAsync(),
        // Working folders that a killed run left behind are removed now, off the UI thread, before any conversion of this run starts.
        _services.GetRequiredService<ConversionOrchestrator>().RecoverAbandonedAsync());

    /// <summary>At a start without the island: puts back what an earlier run that was killed left behind, and then there is nothing again.</summary>
    internal static async Task RepairAsync(IServiceProvider shared, CancellationToken ct)
    {
        await using var services = ServiceRegistration.BuildIslandServices(shared);
        await services.GetRequiredService<Lunar.Application.Focus.PomodoroService>().RecoverAsync(ct);
        await services.GetRequiredService<Lunar.Application.Notifications.BannerHold>().RecoverAsync(ct);
        await services.GetRequiredService<Lunar.Application.Recording.RecordingService>().RecoverAsync(ct);
        await services.GetRequiredService<ConversionOrchestrator>().RecoverAbandonedAsync();
    }

    /// <summary>Opens the island for the user.</summary>
    internal void Open() => _opener.Open();

    /// <summary>The shortcut: opens it, or closes it again.</summary>
    internal void Toggle() => _opener.Toggle();

    /// <summary>False when the page is not there: the user took it out of the island, or the island must not be shown.</summary>
    internal bool OpenSystemPage()
    {
        if (!_navigation.Pages.Contains(IslandPage.System) || _visibility.Has(HideReason.Duplicated))
            return false;
        _navigation.GoTo(IslandPage.System);
        _opener.Open();
        return true;
    }

    /// <summary>The part of the screen that the open island takes, in pixels; null while it is closed or hidden.</summary>
    internal PixelRect? OpenArea()
    {
        if (_window is not { IsVisible: true } window || _viewModel is { State: IslandVisualState.Idle })
            return null;
        var from = window.PointToScreen(new Point(0, 0));
        var to = window.PointToScreen(new Point(window.ActualWidth, window.ActualHeight));
        return new PixelRect((int)from.X, (int)from.Y, (int)(to.X - from.X), (int)(to.Y - from.Y));
    }

    internal void UpdatePlace(IslandSettings island, bool motionOff)
    {
        _position.UpdatePreference(island);
        _toastPresenter.Update(island, motionOff);
    }

    internal void SetInterfaceMotionOff(bool off)
    {
        _shell.SetReduceMotion(off);
        _transition.SetReduceMotion(off);
    }

    internal void SetEyeMotionOff(bool off) => _eyes.ReduceMotion = off;

    internal void SetOutputFolder(string? folder) => _converter.SetDefaultOutputFolder(folder);

    internal void ForgetLyrics() => _services.GetRequiredService<Lunar.Application.Lyrics.LyricsService>().Forget();

    public Task LetGoAsync()
    {
        _leaving = true; // nothing is held any more from here on
        _settings.Changed -= OnBannerSettingChanged;
        if (_window.IsVisible)
            _window.Hide();
        _notifications.Dispose(); // nothing more is read or shown
        return Task.WhenAll(
            Bounded(_notes.FlushForExitAsync(), TimeSpan.FromSeconds(3), "notes.exit.flush.failed"),
            Bounded(Task.Run(PutDoNotDisturbBackAsync), TimeSpan.FromSeconds(8), "pomodoro.exit.failed"),
            // A running recording is saved, not lost (ADR-0022); the engine limits its own finish to 10 s.
            Bounded(Task.Run(_recording.ShutdownAsync), TimeSpan.FromSeconds(12), "recording.exit.save.failed"));
    }

    /// <summary>What needs the UI thread is done when this returns; the services then close without it.</summary>
    public async ValueTask DisposeAsync()
    {
        if (_gone)
            return;
        _gone = true;
        TakeApart();
        // Some services can only be closed asynchronously. The wait is bounded, so one that hangs keeps nothing from going on.
        await Bounded(Task.Run(async () => await _services.DisposeAsync()), TimeSpan.FromSeconds(5), "island.services.close.failed").ConfigureAwait(false);
    }

    private async Task Bounded(Task work, TimeSpan limit, string id)
    {
        try
        {
            await work.WaitAsync(limit).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            _log.Write(new DiagnosticEvent(DiagnosticLevel.Warning, id, "App", "Exit", ErrorCode.Unexpected, ExceptionType: ex.GetType()));
        }
    }

    private void TakeApart()
    {
        _lifetime.Cancel();
        _settings.Changed -= OnSettingsChanged;
        _glass.Changed -= OnGlassChanged;
        SystemParameters.StaticPropertyChanged -= OnSystemParameterChanged;
        _viewModel.PropertyChanged -= OnIslandChanged;
        _activity.Changed -= OnActivityChanged;
        _visibility.Changed -= OnVisibilityChanged;
        _window.PreviewKeyDown -= OnIslandPreviewKeyDown;
        _window.Closed -= OnWindowClosed;

        _duplicates.Dispose();
        _fullscreen.Dispose();
        _outsideClicks.Dispose(); // nothing listens for clicks from here on
        _recordsGuards.Dispose();
        _transition.Dispose();
        _clockLifetime.Dispose();
        _mediaLifetime.Dispose();
        _resetToasts.Dispose();
        _usageLifetime.Dispose();
        _usage.Dispose();
        _notesLifetime.Dispose();
        _activityCards.Dispose();
        _pillDrop.Dispose();
        _notices.Dispose();
        _activity.Dispose();
        _pomodoroPage.Dispose();
        _mediaPill.Dispose();
        _opener.Dispose();
        _records.Dispose();
        _notes.Dispose();
        _lyricsLifetime.Dispose();
        _lyrics.Dispose();
        _media.Dispose();
        _converterBusy.Dispose();
        _converterGuards.Dispose();
        _converterQueue.Dispose();
        _converter.Dispose();
        _system.Dispose();
        _brightnessLifetime.Dispose();
        _brightness.Dispose();
        _brightnessWriter.Dispose();
        _shell.Dispose();
        _eyes.Dispose();
        _position.Dispose();
        _window.Close();
        // WPF holds a model whose changes it cannot be told of (a choice, a row of a list) for as long as something is bound to it, and such a model leads
        // back to the whole island: without this all of it would stay in memory.
        foreach (var view in _views)
            view.DataContext = null;
        _window.DataContext = null;
        _lifetime.Dispose();
    }

    private void OnWindowClosed(object? sender, EventArgs e) => _host.WindowClosed();

    private void OnIslandChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(IslandViewModel.State))
            _host.Moved();
    }

    private void OnActivityChanged(object? sender, EventArgs e) => _host.Changed();

    // ADR-0029, ADR-0031: while there is a reason to hide, Lunar's own pop-ups wait.
    private void OnVisibilityChanged()
    {
        _notifications.TryAgain();
        if (_visibility.HasReason)
            _resetToasts.Dismiss();
        _host.Changed();
    }

    private void OnSettingsChanged(object? sender, SettingsChangedEventArgs e) => _post(() =>
    {
        if (_leaving)
            return;
        var look = e.Current.Appearance;
        ApplyIslandStyle(look.IslandStyle);
        ApplySurface(look);
        _shell.SetEyes(look.Eyes);
        _activity.SetMusicColors(look.MusicColors);
        _navigation.Arrange(Lunar.Application.Shell.PageLayout.Parse(e.Current.Island.Pages, e.Current.Island.HiddenPages));
    });

    private void OnGlassChanged() => ApplySurface(_settings.Current.Appearance);

    private void ApplySurface(AppearanceSettings look) => _window.SetSurface(look.IslandSurface == IslandSurface.Glass && !_glass.IsSolid, look.IslandTransparency);

    // The focus timer's repair first, then the banners' own, and only then is anything held (ADR-0045).
    private async Task RecoverDoNotDisturbAsync()
    {
        await _pomodoro.RecoverAsync(_lifetime.Token);
        await _bannerHold.RecoverAsync(_lifetime.Token);
        if (_leaving || _lifetime.IsCancellationRequested)
            return;
        _settings.Changed += OnBannerSettingChanged;
        ApplyBannerHold(_settings.Current);
    }

    private void OnBannerSettingChanged(object? sender, SettingsChangedEventArgs e) => ApplyBannerHold(e.Current);

    // Never throws, and does nothing when nothing changed.
    private void ApplyBannerHold(LunarSettings settings) => _ = _bannerHold.SetEnabledAsync(settings.Notifications.Enabled && settings.Notifications.HideBanners);

    private async Task PutDoNotDisturbBackAsync()
    {
        await _bannerHold.SetEnabledAsync(false).ConfigureAwait(false); // first, or it would be taken again when the session ends
        await _pomodoro.ShutdownAsync().ConfigureAwait(false);
        await _bannerHold.ShutdownAsync().ConfigureAwait(false);
    }

    private void ApplyIslandStyle(Lunar.Application.Settings.Models.IslandStyle style)
    {
        if (_window is null || _position is null || false)
            return;
        if (_window.OutlineStyle == style && _pendingStyle is null)
            return;
        if (_viewModel.State != IslandVisualState.Idle)
        {
            var wait = _pendingStyle is null;
            _pendingStyle = style;
            if (wait)
                _viewModel.PropertyChanged += ApplyPendingStyle;
            if (_viewModel.CollapseCommand.CanExecute(null))
                _viewModel.CollapseCommand.Execute(null);
            return;
        }

        IslandStyleApplier.Apply(style, _viewModel, _shell!, _window, _position);
    }

    private void ApplyPendingStyle(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName != nameof(IslandViewModel.State) || _viewModel?.State != IslandVisualState.Idle || _pendingStyle is not { } style)
            return;
        _viewModel.PropertyChanged -= ApplyPendingStyle;
        _pendingStyle = null;
        if (_window is not null && _position is not null && _shell is not null)
            IslandStyleApplier.Apply(style, _viewModel, _shell, _window, _position);
    }

    // High Contrast switched: the colours change at once, also while the island is open (ADR-0033 §2); the Notch takes or drops its border (ADR-0027 §7).
    private void OnSystemParameterChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(SystemParameters.HighContrast) && _window is not null)
            _post(() =>
            {
                _window?.ApplyPalette();
                if (_window is not null && _position is not null && _shell is not null && _viewModel is not null && _viewModel.State == IslandVisualState.Idle)
                    IslandStyleApplier.Apply(_window.OutlineStyle, _viewModel, _shell, _window, _position);
            });
    }

    private void OnIslandPreviewKeyDown(object sender, System.Windows.Input.KeyEventArgs e)
    {
        if (e.Key == System.Windows.Input.Key.Escape && _resetToasts?.Dismiss() == true)
            e.Handled = true;
    }
}
