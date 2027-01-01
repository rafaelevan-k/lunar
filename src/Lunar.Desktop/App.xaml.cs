using System.Diagnostics;
using System.Windows;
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
using Lunar.Application.System.UseCases;
using Lunar.Application.Usage;
using Lunar.Conversion.Pipeline;
using Lunar.Desktop.Composition;
using Lunar.Desktop.Features.Converter;
using Lunar.Desktop.Features.Eyes;
using Lunar.Desktop.Features.Introduction;
using Lunar.Desktop.Features.MediaControls;
using Lunar.Desktop.Features.Notes;
using Lunar.Desktop.Features.Settings;
using Lunar.Desktop.Features.SystemControls;
using Lunar.Desktop.Features.Usage;
using Lunar.Desktop.Navigation;
using Lunar.Desktop.Resources;
using Lunar.Desktop.Shell;
using Lunar.Desktop.Themes;
using Lunar.Domain.Shared;
using Lunar.Infrastructure.Startup;
using Microsoft.Extensions.DependencyInjection;

namespace Lunar.Desktop;

/// <summary>
/// Startup and lifetime only (ADR-0008). A second launch asks the running instance to activate itself and exits
/// without creating a window or tray icon. Every shutdown path ends in <see cref="OnExit"/>.
/// </summary>
public partial class App : System.Windows.Application
{
    internal const int ExitStartupFailed = 1;
    internal const int ExitPrimaryUnreachable = 3;

    private readonly CancellationTokenSource _lifetime = new();
    private readonly Stopwatch _uptime = Stopwatch.StartNew();
    private ServiceProvider? _services;
    private IDiagnosticLog? _log;
    private IInstanceCoordinator? _instance;
    private IslandWindow? _window;
    private IslandPositionController? _position;
    private TrayController? _tray;
    private EyeAnimationController? _eyes;
    private IslandTransitionController? _transition;
    private IslandShellView? _shell;
    private SystemPageViewModel? _system;
    private BrightnessWriter? _brightnessWriter;
    private BrightnessCardViewModel? _brightness;
    private BrightnessLifetime? _brightnessLifetime;
    private ClockLifetime? _clockLifetime;
    private MediaPageViewModel? _media;
    private MediaLifetime? _mediaLifetime;
    private ConverterPageViewModel? _converter;
    private ConverterGuardLink? _converterGuards;
    private PillDrop? _pillDrop;
    private IslandNotices? _notices;
    private LyricsViewModel? _lyrics;
    private LyricsLifetime? _lyricsLifetime;
    private IslandNotifications? _notifications;
    private Lunar.Application.Notifications.BannerHold? _bannerHold;
    private Lunar.Application.Dock.TaskbarHold? _taskbarHold;
    private Lunar.Desktop.Glass.GlassPolicy? _glass;
    private Lunar.Desktop.Features.Dock.DockPart? _dock;
    private Lunar.Desktop.Features.Tray.TrayPart? _floatingTray;
    private PageNavigationViewModel? _navigation;
    private Lunar.Desktop.Features.Recorder.RecordsGuardLink? _recordsGuards;
    private OutsideClickController? _outsideClicks;
    private ConverterQueueViewModel? _converterQueue;
    private ConverterBusyLink? _converterBusy;
    private NotesPageViewModel? _notes;
    private Lunar.Desktop.Features.Recorder.RecordsViewModel? _records;
    private IslandActivityController? _activity;
    private ActivityCards? _activityCards;
    private Lunar.Desktop.Features.MediaControls.MediaPillViewModel? _mediaPill;
    private Lunar.Desktop.Features.Translate.TranslationSettingsViewModel? _translationSettings;
    private Lunar.Desktop.Features.Translate.TranslateCoordinator? _translate;
    private OpenShortcutViewModel? _openShortcutSettings;
    private IslandOpener? _opener;
    private Lunar.Application.Focus.PomodoroService? _pomodoro;
    private Lunar.Desktop.Features.Pomodoro.PomodoroPageViewModel? _pomodoroPage;
    private Lunar.Application.Recording.RecordingService? _recording;
    private NotesLifetime? _notesLifetime;
    private UsagePageViewModel? _usage;
    private UsageLifetime? _usageLifetime;
    private UsageResetNotifier? _resetToasts;
    private ResetToastPresenter? _toastPresenter;
    private Lunar.Desktop.Features.Updates.UpdatePromptViewModel? _updatePrompt;
    private Lunar.Desktop.Features.Updates.UpdatePromptPresenter? _updatePresenter;
    private SettingsService? _settingsService;
    private ThemeApplier? _theme;
    private SettingsApplier? _settingsApplier;
    private SettingsWindowLauncher? _settingsWindow;
    private IntroductionLauncher? _introduction;
    private StartupSwitch? _startupSwitch;
    private CaptureExclusionGuard? _capture;
    private DuplicateDisplayHider? _duplicates;
    private IslandVisibility? _visibility;
    private FullscreenHider? _fullscreen;

    // async void is limited to this framework override and every path is guarded.
    protected override async void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        if (UninstallMode.From(e.Args) is { } uninstall)
        {
            RunUninstallCleanup(uninstall);
            return;
        }

        try
        {
            await StartAsync();
        }
        catch (Exception ex)
        {
            // Never restart automatically. Only the exception type is recorded (ADR-0009).
            if (_log is not null)
                _log.Write(new DiagnosticEvent(DiagnosticLevel.Error, "app.startup.failed", "App", "Start",
                    ErrorCode.Unexpected, ExceptionType: ex.GetType()));
            else
                Trace.TraceError("Startup failed before logging was available: " + ex.GetType().Name);
            Shutdown(ExitStartupFailed);
        }
    }

    // ADR-0018: run by the MSI on a full uninstall only. No island, tray, logger or single-instance role: the logger would recreate the
    // data folder the user may be deleting. The installer ignores the exit code but logs it (see UninstallMode for the values).
    private void RunUninstallCleanup(UninstallMode mode)
    {
        int exitCode;
        try
        {
            // Run as LocalSystem (not as the user) this process would see the wrong registry and profile, and a question would be shown
            // where nobody can answer it. Do nothing then; the exit code records it in the installer log.
            if (System.Security.Principal.WindowsIdentity.GetCurrent().IsSystem)
            {
                Shutdown(UninstallMode.ExitRunningAsSystem);
                return;
            }

            Strings.Use(Strings.FromWindows(System.Globalization.CultureInfo.CurrentUICulture));
            // The question is a Lunar window too, so it is hidden from screen sharing like the others (ADR-0019).
            using var capture = new CaptureExclusionGuard(new Lunar.Windows.Shell.WindowsCaptureExclusion());
            capture.StartWatching();
            var deleteData = mode.MayAsk && MessageBox.Show(
                Strings.Get("Uninstall.DeleteDataQuestion"),
                Strings.Get("Uninstall.Title"),
                MessageBoxButton.YesNo,
                MessageBoxImage.Question,
                MessageBoxResult.No) == MessageBoxResult.Yes;
            // The taskbar first: its marker is in the data folder (ADR-0049).
            using var taskbar = new Lunar.Windows.Shell.WindowsTaskbarControl();
            Task.Run(() => Lunar.Application.Dock.TaskbarHold.RepairAsync(taskbar,
                new Lunar.Infrastructure.Focus.FileFocusSessionMarker(fileName: Lunar.Infrastructure.Focus.FileFocusSessionMarker.TaskbarFileName),
                onlyFrom: null, CancellationToken.None)).Wait(TimeSpan.FromSeconds(5));
            var result = new UninstallCleanup(new StartupRegistrationService(Environment.ProcessPath ?? string.Empty),
                UninstallCleanup.DefaultDataFolder).Run(deleteData);
            exitCode = UninstallMode.ExitCodeFor(result);
        }
        catch (Exception ex)
        {
            Trace.TraceError("Uninstall cleanup failed: " + ex.GetType().Name);
            exitCode = UninstallMode.ExitUnexpected;
        }

        Shutdown(exitCode);
    }

    private async Task StartAsync()
    {
        _services = ServiceRegistration.BuildServiceProvider();
        _log = _services.GetRequiredService<IDiagnosticLog>();
        _instance = _services.GetRequiredService<IInstanceCoordinator>();

        var role = _instance.Start();
        if (role.IsFailure)
        {
            _log.Write(new DiagnosticEvent(DiagnosticLevel.Error, "instance.check.failed", "App", "Start", role.Error!.Code));
            Shutdown(ExitStartupFailed);
            return;
        }

        if (role.Value == InstanceRole.Secondary)
        {
            var activation = await _instance.RequestPrimaryActivationAsync(_lifetime.Token);
            if (activation.IsFailure)
                _log.Write(new DiagnosticEvent(DiagnosticLevel.Warning, "instance.activation.failed", "App", "Start", activation.Error!.Code));
            else
                _log.Write(new DiagnosticEvent(DiagnosticLevel.Information, "app.start.secondary", "App", "Start"));
            Shutdown(activation.IsSuccess ? 0 : ExitPrimaryUnreachable);
            return;
        }

        // Settings never block startup: an unreadable file means defaults (the repository already logged why).
        _settingsService = _services.GetRequiredService<SettingsService>();
        var loaded = await _settingsService.LoadAsync(_lifetime.Token);
        if (_services is null)
            return; // shut down while the file was being read
        var settings = _settingsService.Current;

        // The language is fixed once, before any view exists (ADR-0017): the saved choice, or Windows' display language when none is saved.
        Strings.Use(settings.Locale ?? Strings.FromWindows(System.Globalization.CultureInfo.CurrentUICulture));
        System.Globalization.CultureInfo.DefaultThreadCurrentUICulture = Strings.Culture;
        Action<Action> toUi = work => { if (Dispatcher.CheckAccess()) work(); else Dispatcher.BeginInvoke(work); };

        // The palette (dark, light, Windows' choice, High Contrast) is in place before any view exists, so nothing flashes the wrong colours.
        _theme = new ThemeApplier(
            Resources,
            _services.GetRequiredService<ISystemThemeSource>(),
            () => SystemParameters.HighContrast,
            name => new ResourceDictionary { Source = new Uri("Themes/" + name, UriKind.Relative) },
            toUi);
        _theme.Apply(settings.Appearance.Theme);

        // Before any window exists: every Lunar window, tooltip, menu, picker and message box is hidden from screen sharing (ADR-0019).
        _capture = new CaptureExclusionGuard(_services.GetRequiredService<ICaptureExclusion>());
        _capture.StartWatching();
        _glass = new Lunar.Desktop.Glass.GlassPolicy(_services.GetRequiredService<ISystemThemeSource>(), _capture, toUi); // ADR-0049

        var viewModel = _islandViewModel = _services.GetRequiredService<IslandViewModel>();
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
            toUi,
            new DispatcherOneShotTimer(),
            TimeProvider.System,
            _log);
        // ADR-0028, FE-41: screen translation. The shortcut, the System page button and the tray item all run the same trigger.
        _translationSettings = new Lunar.Desktop.Features.Translate.TranslationSettingsViewModel(
            _settingsService,
            _services.GetRequiredService<Lunar.Application.Abstractions.Translate.ITranslationKeyStore>(),
            _services.GetRequiredService<Lunar.Application.Abstractions.Translate.ITextTranslator>(),
            _services.GetRequiredService<IGlobalShortcut>(),
            toUi,
            _log);
        var capture = _capture;
        _translate = new Lunar.Desktop.Features.Translate.TranslateCoordinator(
            _services.GetRequiredService<Lunar.Application.Translate.ScreenTranslationService>(),
            _services.GetRequiredService<IGlobalShortcut>(),
            _settingsService,
            _translationSettings,
            toUi,
            () => _settingsWindow?.Show(SettingsCategory.Translation),
            () => Strings.Culture.Name,
            (message, needsSettings) => Lunar.Desktop.Features.Translate.TranslateNoticeWindow.Show(message, needsSettings ? () => _settingsWindow?.Show(SettingsCategory.Translation) : null, w => capture?.Attach(w)),
            w => capture?.Attach(w),
            log: _log);
        _system = new SystemPageViewModel(
            _services.GetRequiredService<IVolumeService>(),
            _services.GetRequiredService<IWifiService>(),
            _services.GetRequiredService<IBluetoothService>(),
            _services.GetRequiredService<ILocaleClock>(),
            _services.GetRequiredService<ISystemSettingsLauncher>(),
            work => { if (Dispatcher.CheckAccess()) work(); else Dispatcher.BeginInvoke(work); },
            _log)
        {
            Brightness = _brightness,
            TranslateCommand = _translate.TranslateCommand
        };
        _media = new MediaPageViewModel(
            _services.GetRequiredService<MediaSessionTracker>(),
            _services.GetRequiredService<MediaTransport>(),
            _services.GetRequiredService<SeekMedia>(),
            work => { if (Dispatcher.CheckAccess()) work(); else Dispatcher.BeginInvoke(work); },
            _log);
        // ADR-0046: nothing is looked up before the user opens the lyrics.
        _lyrics = new LyricsViewModel(_media, _services.GetRequiredService<Lunar.Application.Lyrics.LyricsService>(), "LRCLIB (lrclib.net)", toUi, _log);
        _media.UseLyrics(_lyrics);
        _converterQueue = new ConverterQueueViewModel(
            _services.GetRequiredService<StartConversion>(),
            _services.GetRequiredService<IConversionQueue>(),
            _services.GetRequiredService<IOutputRevealer>(),
            toUi,
            _log);
        _converter = new ConverterPageViewModel(
            _services.GetRequiredService<IConversionPlanner>(),
            _services.GetRequiredService<IRendererAvailability>(),
            _services.GetRequiredService<IFilePicker>(),
            _services.GetRequiredService<IFolderPicker>(),
            _converterQueue,
            toUi,
            _log);
        var pages = IslandShellView.CreatePlaceholderPages(navigation.Titles).ToList();
        pages[(int)IslandPage.System] = new SystemPage { DataContext = _system };
        pages[(int)IslandPage.Media] = new MediaPage { DataContext = _media };
        _pomodoroPage = new Lunar.Desktop.Features.Pomodoro.PomodoroPageViewModel(
            _services.GetRequiredService<Lunar.Application.Focus.PomodoroService>(),
            _services.GetRequiredService<ISystemSettingsLauncher>(),
            toUi,
            TimeProvider.System,
            _log);
        pages[(int)IslandPage.Pomodoro] = new Lunar.Desktop.Features.Pomodoro.PomodoroPage { DataContext = _pomodoroPage };
        pages[(int)IslandPage.Converter] = new ConverterPage { DataContext = _converter };
        _usage = new UsagePageViewModel(
            _services.GetRequiredService<UsageMonitor>(),
            _settingsService,
            toUi,
            _log);
        _notes = new NotesPageViewModel(
            _services.GetRequiredService<NotesService>(),
            toUi,
            new DispatcherOneShotTimer(),
            new DispatcherOneShotTimer(),
            TimeProvider.System,
            _log);
        _records = new Lunar.Desktop.Features.Recorder.RecordsViewModel(
            _services.GetRequiredService<Lunar.Application.Recording.RecordingService>(),
            _services.GetRequiredService<IFolderPicker>(),
            _services.GetRequiredService<IOutputRevealer>(),
            _services.GetRequiredService<ISystemSettingsLauncher>(),
            toUi,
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
            activity => _settingsService?.Current.Island.ActivityCard == true && _activityCards?.CanShow(activity) == true);
        var allPages = new RelayCommand(() => viewModel.ShowPages());
        var notificationCard = new Lunar.Desktop.Features.Notifications.NotificationCard();
        _shell.SetCards(new Dictionary<IslandActivity, FrameworkElement>
        {
            [IslandActivity.Notification] = notificationCard,
            [IslandActivity.MediaPlaying] = new Lunar.Desktop.Features.Cards.MediaCard { DataContext = _media, AllPagesCommand = allPages },
            [IslandActivity.FocusCountdown] = new Lunar.Desktop.Features.Cards.FocusCard { DataContext = _pomodoroPage, AllPagesCommand = allPages },
            [IslandActivity.Recording] = new Lunar.Desktop.Features.Cards.RecordingCard { DataContext = _records, AllPagesCommand = allPages }
        });
        _activity = new IslandActivityController(
            viewModel,
            _shell,
            _records,
            new Lunar.Desktop.Features.Recorder.RecordingPillView { DataContext = _records, ExpandCommand = activityPages.CommandFor(IslandActivity.Recording) },
            _pomodoroPage,
            new Lunar.Desktop.Features.Pomodoro.FocusPillView { DataContext = _pomodoroPage, ExpandCommand = activityPages.CommandFor(IslandActivity.FocusCountdown) },
            _mediaPill = new Lunar.Desktop.Features.MediaControls.MediaPillViewModel(
                _media,
                _services.GetRequiredService<Lunar.Application.Abstractions.Audio.IPlaybackLevelSource>(),
                _settingsService,
                new DispatcherOneShotTimer(),
                toUi,
                _log),
            new Lunar.Desktop.Features.MediaControls.MediaPillView
            {
                DataContext = _mediaPill,
                ExpandCommand = activityPages.CommandFor(IslandActivity.MediaPlaying)
            });
        _activity.AttachTranslation(_translate, new Lunar.Desktop.Features.Translate.TranslatingPillView(_translate.CancelCommand));
        _window = new IslandWindow { DataContext = viewModel, ViewContent = _shell };
        _capture.Attach(_window); // excluded when its handle is created, before it is first shown
        MainWindow = _window;
        _position = new IslandPositionController(_window, viewModel, _services.GetRequiredService<IWindowEnvironment>(), _log, settings.Island);
        _transition = new IslandTransitionController(_window, viewModel, motionOff);
        // ADR-0027: the outline before the first placement, so the Notch is never seen floating; it follows the setting and High Contrast after that.
        _window.IslandPalette = IslandPalette.Load;
        _window.Backdrop = _services.GetRequiredService<IScreenBackdrop>();
        IslandStyleApplier.Apply(settings.Appearance.IslandStyle, viewModel, _shell, _window, _position, place: false);
        ApplyIslandSurface(settings.Appearance); // FE-78
        _glass!.Changed += () => ApplyIslandSurface(_settingsService!.Current.Appearance);
        _shell.SetEyes(settings.Appearance.Eyes); // ADR-0043
        _activity.AttachWindow(_window); // the line around the Pill follows the activity (ADR-0033)
        _activity.SetMusicColors(settings.Appearance.MusicColors); // and the open island takes the colour of the music (ADR-0044)
        _activity.AttachSecond(new SecondActivityView(_mediaPill, _pomodoroPage), activityPages.Open); // a second activity beside the pill (ADR-0037)
        _pillDrop = new PillDrop(_window.PillElement, viewModel, _activity, navigation, _converter, new DispatcherOneShotTimer()); // ADR-0042
        _settingsService.Changed += (_, e) => toUi(() =>
        {
            ApplyIslandStyle(e.Current.Appearance.IslandStyle);
            ApplyIslandSurface(e.Current.Appearance);
            _shell?.SetEyes(e.Current.Appearance.Eyes);
            _activity?.SetMusicColors(e.Current.Appearance.MusicColors);
            navigation.Arrange(Lunar.Application.Shell.PageLayout.Parse(e.Current.Island.Pages, e.Current.Island.HiddenPages));
        });
        SystemParameters.StaticPropertyChanged += OnSystemParameterChanged;
        _position.Start(); // placed before it is shown; a listener failure is logged inside and the window stays placed
        // ADR-0029: decided before the first show, so a duplicated projector never sees the island, not even for a moment.
        _visibility = new IslandVisibility(new IslandWindowVisibility(_window, viewModel)); // the one owner of the reasons to hide (ADR-0031)
        _visibility.Follow(viewModel);
        // ADR-0038: short notices in the closed island, never while it is off the screen.
        _notices = new IslandNotices(viewModel, _activity, _shell, navigation, _services.GetRequiredService<Lunar.Application.Notices.NoticeMonitor>(), _converterQueue,
            _services.GetRequiredService<IVolumeService>(), _services.GetRequiredService<IBrightnessService>(), _settingsService, () => _visibility.IsHidden, new DispatcherOneShotTimer(), toUi);
        // ADR-0045: Windows' notifications, one after the other, in the same island.
        _bannerHold = _services.GetRequiredService<Lunar.Application.Notifications.BannerHold>();
        var notificationSound = _services.GetRequiredService<INotificationSound>();
        var appLauncher = _services.GetRequiredService<IAppLauncher>();
        _notifications = new IslandNotifications(viewModel, _activity, _shell, notificationCard,
            _services.GetRequiredService<INotificationFeed>(), new Lunar.Application.Notifications.NotificationQueue(TimeProvider.System), _settingsService,
            _bannerHold.WantsSilenceAsync, notificationSound.Play, app => appLauncher.Open(app),
            () => _visibility?.HasReason == true, () => _activity?.IsDropping == true, new DispatcherOneShotTimer(), TimeProvider.System, toUi);
        _visibility.Changed += () => _notifications?.TryAgain();
        _opener = new IslandOpener(viewModel, _visibility, new IslandWindowKeyboard(_window, _shell), _services.GetRequiredService<IForegroundReturn>());
        _duplicates = new DuplicateDisplayHider(
            _services.GetRequiredService<IDisplayDuplication>(),
            _services.GetRequiredService<IWindowEnvironment>(),
            _settingsService,
            _visibility.For(HideReason.Duplicated),
            toUi,
            _log);
        _duplicates.Start();
        _visibility.Set(HideReason.Duplicated, _duplicates.IsHidden);
        // ADR-0031: and a film or a slide show that already fills the display is not covered either.
        _fullscreen = new FullscreenHider(
            _services.GetRequiredService<IFullscreenMonitor>(),
            _services.GetRequiredService<IWindowEnvironment>(),
            _settingsService,
            () => _position?.CurrentDisplayId,
            _visibility,
            new DispatcherOneShotTimer(),
            toUi,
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
            _toastPresenter = new ResetToastPresenter(_services.GetRequiredService<IWindowEnvironment>(), settings.Island, motionOff, _log, _capture),
            new DispatcherOneShotTimer(),
            new DispatcherOneShotTimer(),
            toUi,
            () => _pomodoro?.IsSessionActive == true || _visibility?.HasReason == true);
        _window.PreviewKeyDown += OnIslandPreviewKeyDown;
        // What keeps the island open comes from several places; each reports for itself (ADR-0030).
        var guards = new Lunar.Application.Shell.IslandGuardSet(viewModel.SetGuards);
        _converterGuards = new ConverterGuardLink(guards, _converter);
        _recordsGuards = new Lunar.Desktop.Features.Recorder.RecordsGuardLink(guards, _records);
        _outsideClicks = new OutsideClickController(_window, viewModel, _services.GetRequiredService<IPointerClickWatcher>(), _settingsService,
            guards, new DispatcherOneShotTimer(), toUi);
        _converterBusy = new ConverterBusyLink(viewModel, _converterQueue);
        // ADR-0025, FE-38: the new-version prompt, held back while a recording or a focus session shows in the island. After Install now has handed
        // over to Windows Installer, Lunar closes the usual way so its files can be replaced; the MSI starts it again.
        _updatePrompt = new Lunar.Desktop.Features.Updates.UpdatePromptViewModel(
            _services.GetRequiredService<Lunar.Application.Updates.UpdateService>(),
            toUi,
            () => _activity?.Current is IslandActivity.Recording or IslandActivity.FocusCountdown || _visibility?.HasReason == true,
            () => Shutdown(0),
            _log);
        _activity.Changed += (_, _) => _updatePrompt?.Refresh();
        _settingsService.Changed += (_, _) => toUi(() => _updatePrompt?.Refresh()); // the Settings line follows the switch
        _updatePresenter = new Lunar.Desktop.Features.Updates.UpdatePromptPresenter(
            _updatePrompt, _services.GetRequiredService<IWindowEnvironment>(), settings.Island, motionOff, _log, _capture);
        // Settings: its own window from the tray, and every saved change takes effect at once (ADR-0016). The same Apply runs now for the saved values.
        // One Start with Windows switch shared by the Settings window and the tray, so both always show the same state (FE-26, BE-29).
        _startupSwitch = new StartupSwitch(_services.GetRequiredService<IStartupRegistration>(), _log);
        var openShortcut = _services.GetRequiredService<Lunar.Application.Shell.UseCases.OpenIslandShortcut>();
        openShortcut.Pressed += () => toUi(() => _opener?.Toggle());
        _openShortcutSettings = new OpenShortcutViewModel(_settingsService, openShortcut, toUi, _log);
        _settingsWindow = new SettingsWindowLauncher(
            _settingsService,
            _services.GetRequiredService<IWindowEnvironment>(),
            _services.GetRequiredService<IFolderPicker>(),
            toUi,
            _services.GetRequiredService<DiagnosticsRun>().Enabled,
            _log,
            startup: _startupSwitch,
            capture: _capture,
            updates: _updatePrompt,
            translation: _translationSettings,
            openShortcut: _openShortcutSettings,
            showIntroduction: () => _introduction?.Show(),
            forgetLyrics: ForgetLyricsAsync,
            frame: _services.GetRequiredService<IWindowFrame>(),
            glass: _glass);
        _introduction = new IntroductionLauncher(
            _settingsService,
            _settingsWindow.NewModel,
            () => openShortcut.State == Lunar.Application.Shell.UseCases.OpenShortcutState.Working ? _settingsService.Current.Island.OpenShortcut : null,
            _capture,
            _log,
            frame: _services.GetRequiredService<IWindowFrame>());
        _settingsApplier = new SettingsApplier(
            _settingsService,
            toUi,
            () => SystemParameters.ClientAreaAnimation,
            _theme,
            island => _position?.UpdatePreference(island),
            (island, off) =>
            {
                _toastPresenter?.Update(island, off);
                _updatePresenter?.Update(island, off);
            },
            off =>
            {
                _shell?.SetReduceMotion(off);
                _transition?.SetReduceMotion(off);
            },
            off =>
            {
                if (_eyes is not null)
                    _eyes.ReduceMotion = off;
            },
            folder => _converter?.SetDefaultOutputFolder(folder));
        _settingsApplier.Apply(settings);
        _tray = new TrayController(OpenIsland, Shutdown, openSettings: _settingsWindow.Show, startup: _startupSwitch,
            translate: () => _ = _translate?.TriggerAsync());
        // ADR-0029, ADR-0031: while there is a reason to hide, Lunar's own pop-ups wait and the tray says why.
        ShowHiddenReason();
        _visibility.Changed += () =>
        {
            if (_visibility?.HasReason == true)
                _resetToasts?.Dismiss();
            _updatePrompt?.Refresh();
            ShowHiddenReason();
        };
        _ = _translate.StartAsync(); // registers the shortcut; a shortcut another app holds is said in Settings
        var shortcutReady = openShortcut.StartAsync(_lifetime.Token); // the same for the one that opens the island (ADR-0032)
        _instance.ActivationRequested += OnActivationRequested;
        _log.Write(new DiagnosticEvent(DiagnosticLevel.Information, "app.start.primary", "App", "Start"));

        // ADR-0039: only on the very first start, after the shortcut is known to work or not, because the introduction names it.
        if (IntroductionLauncher.IsFirstStart(loaded))
            _ = IntroduceAsync(shortcutReady);

        // The window is already on screen; the cards fill in as each reading arrives.
        // Working folders that a killed run left behind are removed now, off the UI thread, before any conversion of this run starts.
        await Task.WhenAll(
            _system.InitializeAsync(_lifetime.Token),
            _brightness.InitializeAsync(_lifetime.Token),
            _media.InitializeAsync(_lifetime.Token),
            _usage.InitializeAsync(_lifetime.Token),
            _notes.InitializeAsync(_lifetime.Token),
            RemoveLegacyUsageTokenAsync(),
            (_recording = _services.GetRequiredService<Lunar.Application.Recording.RecordingService>()).RecoverAsync(_lifetime.Token),
            RecoverDoNotDisturbAsync(),
            StartDockAsync(toUi),
            _services.GetRequiredService<ConversionOrchestrator>().RecoverAbandonedAsync());

        // ADR-0025: an installer left from an update is removed off the UI thread, then the daily check is scheduled (the first one after 30 s).
        var updates = _services.GetRequiredService<Lunar.Application.Updates.UpdateService>();
        await Task.Run(updates.Start);
    }

    // ADR-0049: a taskbar that a killed run left away comes back first; then the dock, when it is on.
    private async Task StartDockAsync(Action<Action> toUi)
    {
        _taskbarHold = _services!.GetRequiredService<Lunar.Application.Dock.TaskbarHold>();
        await _taskbarHold.RecoverAsync();
        if (_lifetime.IsCancellationRequested || _services is null)
            return;
        _dock = new Lunar.Desktop.Features.Dock.DockPart(
            _settingsService!,
            _services.GetRequiredService<IWindowEnvironment>(),
            _services.GetRequiredService<IFullscreenMonitor>(),
            new Lunar.Desktop.Features.Dock.TaskbarAway(_taskbarHold),
            _services.GetRequiredService<IScreenStrip>(),
            _services.GetRequiredService<IScreenBackdrop>(),
            _glass!,
            () => new Lunar.Desktop.Features.Dock.DockViewModel(_settingsService!, _services.GetRequiredService<IAppWindows>(), _services.GetRequiredService<IAppCatalog>(),
                _services.GetRequiredService<IShellPanels>(), toUi, _log),
            TakeOverPinsAsync,
            _capture,
            toUi,
            _log,
            _services.GetRequiredKeyedService<IGlobalShortcut>("dock"),
            _services.GetRequiredService<IForegroundReturn>());
        StartTray(toUi);
        _dock.Start();
    }

    // ADR-0049: the floating tray, when it is on. The dock leaves room for it and the open island goes before it.
    private void StartTray(Action<Action> toUi)
    {
        var dock = _dock!;
        var taskbar = _services!.GetRequiredService<ITaskbarControl>();
        _floatingTray = new Lunar.Desktop.Features.Tray.TrayPart(
            _settingsService!,
            _services!.GetRequiredService<IWindowEnvironment>(),
            _services!.GetRequiredService<IFullscreenMonitor>(),
            _services!.GetRequiredService<IScreenBackdrop>(),
            _glass!,
            () => new Lunar.Desktop.Features.Tray.TrayViewModel(_settingsService!, _services!.GetRequiredService<ILocaleClock>(), _services!.GetRequiredService<IWifiService>(),
                _services!.GetRequiredKeyedService<IPowerSource>("tray"), _services!.GetRequiredService<IPcLoadSource>(), _services!.GetRequiredService<IDownloadSource>(), _services!.GetRequiredService<IShellPanels>(), _services!.GetRequiredService<ISystemSettingsLauncher>(),
                OpenSystemPage, toUi, new DispatcherOneShotTimer(), new DispatcherOneShotTimer()),
            () => (_taskbarHold?.IsHeld == true, taskbar.HidesItself() is { IsSuccess: true, Value: true }),
            _capture,
            toUi,
            _log)
        {
            OpenIsland = OpenIslandArea
        };
        _floatingTray.WidthChanged += () => dock.Beside = _floatingTray?.BesideDock ?? 0;
        dock.TaskbarMoved += () => _floatingTray?.Arrange();
        // After the window has its new size.
        _islandViewModel!.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(IslandViewModel.State))
                Dispatcher.BeginInvoke(() => _floatingTray?.Arrange(), System.Windows.Threading.DispatcherPriority.Loaded);
        };
        _floatingTray.Start();
    }

    // False when the page is not there: the user took it out of the island, or the island must not be shown.
    private bool OpenSystemPage()
    {
        if (_navigation is null || _opener is null || !_navigation.Pages.Contains(IslandPage.System) || _visibility?.Has(HideReason.Duplicated) != false)
            return false;
        _navigation.GoTo(IslandPage.System);
        _opener.Open();
        return true;
    }

    private Lunar.Application.Shell.Models.PixelRect? OpenIslandArea()
    {
        if (_window is not { IsVisible: true } window || _islandViewModel is null or { State: IslandVisualState.Idle })
            return null;
        var from = window.PointToScreen(new Point(0, 0));
        var to = window.PointToScreen(new Point(window.ActualWidth, window.ActualHeight));
        return new Lunar.Application.Shell.Models.PixelRect((int)from.X, (int)from.Y, (int)(to.X - from.X), (int)(to.Y - from.Y));
    }

    // The first dock has the apps of the Windows taskbar. They can only be read while it is there; an empty answer is asked for again next time.
    private async Task TakeOverPinsAsync(CancellationToken ct)
    {
        if (_settingsService!.Current.Dock.Pins is not null)
            return;
        var catalog = _services!.GetRequiredService<IAppCatalog>();
        var pins = await Task.Run(() => Lunar.Application.Dock.DockPins.From(catalog.OnTaskbar()), ct);
        if (pins.Keys.Count > 0)
            await _settingsService.UpdateAsync(s => s.Dock.Pins is null ? s with { Dock = s.Dock with { Pins = pins.Text } } : s, ct);
    }

    // The focus timer's repair first, then the banners' own, and only then is anything held (ADR-0045).
    private async Task RecoverDoNotDisturbAsync()
    {
        await _pomodoro!.RecoverAsync(_lifetime.Token);
        await _bannerHold!.RecoverAsync(_lifetime.Token);
        if (_lifetime.IsCancellationRequested)
            return; // shutting down: nothing is held any more
        _settingsService!.Changed += (_, e) => ApplyBannerHold(e.Current);
        ApplyBannerHold(_settingsService.Current);
    }

    // Never throws, and does nothing when nothing changed.
    private void ApplyBannerHold(Lunar.Application.Settings.Models.LunarSettings settings) =>
        _ = _bannerHold?.SetEnabledAsync(settings.Notifications.Enabled && settings.Notifications.HideBanners);

    private async Task PutDoNotDisturbBackAsync()
    {
        if (_bannerHold is not null)
            await _bannerHold.SetEnabledAsync(false).ConfigureAwait(false); // first, or it would be taken again when the session ends
        if (_pomodoro is not null)
            await _pomodoro.ShutdownAsync().ConfigureAwait(false);
        if (_bannerHold is not null)
            await _bannerHold.ShutdownAsync().ConfigureAwait(false);
    }

    private async Task<bool> ForgetLyricsAsync(CancellationToken ct)
    {
        if (_services is null)
            return false;
        var cleared = await _services.GetRequiredService<Lunar.Application.Abstractions.Media.ILyricsCache>().ClearAsync(ct);
        _services.GetRequiredService<Lunar.Application.Lyrics.LyricsService>().Forget();
        return cleared.IsSuccess;
    }

    private async Task IntroduceAsync(Task ready)
    {
        try
        {
            await ready;
        }
        catch (OperationCanceledException)
        {
            return; // shutting down
        }

        _introduction?.Show();
    }

    // ADR-0015: a token pasted earlier (from "claude setup-token") can never read usage, so it is deleted once instead of staying on disk.
    private async Task RemoveLegacyUsageTokenAsync()
    {
        try
        {
            var store = _services?.GetRequiredService<IUsageTokenStore>();
            if (store is null)
                return;
            var has = await store.HasTokenAsync(_lifetime.Token);
            if (has.IsSuccess && has.Value && (await store.RemoveAsync(_lifetime.Token)).IsSuccess)
                _log?.Write(new DiagnosticEvent(DiagnosticLevel.Information, "usage.legacy_token.removed", "App", "Start"));
        }
        catch (OperationCanceledException)
        {
            // shutting down
        }
    }

    private Lunar.Application.Settings.Models.IslandStyle? _pendingStyle;
    private IslandViewModel? _islandViewModel;

    /// <summary>
    /// The island style changed in Settings (ADR-0027 §6): an open island collapses first and takes the new outline once it is the pill again, so the
    /// outline never changes in the middle of the panel. A recording or a focus session keeps running. UI thread only.
    /// </summary>
    private void ApplyIslandSurface(Lunar.Application.Settings.Models.AppearanceSettings look) =>
        _window?.SetSurface(look.IslandSurface == Lunar.Application.Settings.Models.IslandSurface.Glass && _glass?.IsSolid == false, look.IslandTransparency);

    private void ApplyIslandStyle(Lunar.Application.Settings.Models.IslandStyle style)
    {
        if (_window is null || _position is null || _islandViewModel is null)
            return;
        if (_window.OutlineStyle == style && _pendingStyle is null)
            return;
        if (_islandViewModel.State != IslandVisualState.Idle)
        {
            var wait = _pendingStyle is null;
            _pendingStyle = style;
            if (wait)
                _islandViewModel.PropertyChanged += ApplyPendingStyle;
            if (_islandViewModel.CollapseCommand.CanExecute(null))
                _islandViewModel.CollapseCommand.Execute(null);
            return;
        }

        IslandStyleApplier.Apply(style, _islandViewModel, _shell!, _window, _position);
    }

    private void ApplyPendingStyle(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName != nameof(IslandViewModel.State) || _islandViewModel?.State != IslandVisualState.Idle || _pendingStyle is not { } style)
            return;
        _islandViewModel.PropertyChanged -= ApplyPendingStyle;
        _pendingStyle = null;
        if (_window is not null && _position is not null && _shell is not null)
            IslandStyleApplier.Apply(style, _islandViewModel, _shell, _window, _position);
    }

    // High Contrast switched: the colours change at once, also while the island is open (ADR-0033 §2); the Notch takes or drops its border (ADR-0027 §7).
    private void OnSystemParameterChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(SystemParameters.HighContrast) && _window is not null)
            Dispatcher.BeginInvoke(() =>
            {
                _window?.ApplyPalette();
                if (_window is not null && _position is not null && _shell is not null && _islandViewModel is not null && _islandViewModel.State == IslandVisualState.Idle)
                    IslandStyleApplier.Apply(_window.OutlineStyle, _islandViewModel, _shell, _window, _position);
            });
    }

    private void OnIslandPreviewKeyDown(object sender, System.Windows.Input.KeyEventArgs e)
    {
        if (e.Key == System.Windows.Input.Key.Escape && _resetToasts?.Dismiss() == true)
            e.Handled = true;
    }

    // Raised on a thread-pool thread by the coordinator; the window must be touched on the Dispatcher.
    private void OnActivationRequested()
    {
        _log?.Write(new DiagnosticEvent(DiagnosticLevel.Debug, "app.activation.requested", "App", "Activate"));
        Dispatcher.BeginInvoke(OpenIsland);
    }

    private void ShowHiddenReason()
    {
        _tray?.SetHiddenForDuplicate(_visibility?.Has(HideReason.Duplicated) == true);
        _tray?.SetHiddenForFullscreen(_visibility?.Has(HideReason.Fullscreen) == true);
    }

    // The tray and a second launch (ADR-0031 §7). UI thread only.
    private void OpenIsland() => _opener?.Open();

    protected override void OnExit(ExitEventArgs e)
    {
        // The Windows taskbar comes back before anything else, also when Windows itself is closing (ADR-0049). Nothing here comes back to this thread.
        var taskbarBack = _taskbarHold is null ? Task.CompletedTask : Task.Run(_taskbarHold.ShutdownAsync);

        // The open note is saved before anything is torn down. The save never comes back to this thread (the service and repository use
        // the thread pool), so waiting here cannot deadlock; it is bounded so a stuck disk never keeps Lunar from closing.
        try
        {
            _notes?.FlushForExitAsync().Wait(TimeSpan.FromSeconds(3));
        }
        catch (AggregateException ex)
        {
            _log?.Write(new DiagnosticEvent(DiagnosticLevel.Warning, "notes.exit.flush.failed", "App", "Exit", ErrorCode.Unexpected,
                ExceptionType: ex.InnerException?.GetType()));
        }

        // Do Not Disturb is put back, whatever else happens at exit (ADR-0023). As for the note above, nothing here comes back to this thread.
        try
        {
            _notifications?.Dispose(); // nothing more is read or shown
            _notifications = null;
            Task.Run(PutDoNotDisturbBackAsync).Wait(TimeSpan.FromSeconds(8));
        }
        catch (AggregateException ex)
        {
            _log?.Write(new DiagnosticEvent(DiagnosticLevel.Warning, "pomodoro.exit.failed", "App", "Exit", ErrorCode.Unexpected,
                ExceptionType: ex.InnerException?.GetType()));
        }

        taskbarBack.Wait(TimeSpan.FromSeconds(8)); // never fails; what is left the guard repairs

        // A running recording is saved, not lost (ADR-0022). The same reasoning as the note above; the engine limits its own finish to 10 s.
        try
        {
            _recording?.ShutdownAsync().Wait(TimeSpan.FromSeconds(12));
        }
        catch (AggregateException ex)
        {
            _log?.Write(new DiagnosticEvent(DiagnosticLevel.Warning, "recording.exit.save.failed", "App", "Exit", ErrorCode.Unexpected,
                ExceptionType: ex.InnerException?.GetType()));
        }

        _lifetime.Cancel();
        _floatingTray?.Dispose();
        _floatingTray = null;
        _dock?.Dispose();
        _dock = null;
        if (_instance is not null)
            _instance.ActivationRequested -= OnActivationRequested;
        _settingsApplier?.Dispose();
        _settingsApplier = null;
        _introduction?.Dispose();
        _introduction = null;
        _settingsWindow?.Dispose();
        _settingsWindow = null;
        _startupSwitch = null;
        _duplicates?.Dispose();
        _duplicates = null;
        _fullscreen?.Dispose();
        _fullscreen = null;
        _outsideClicks?.Dispose(); // nothing listens for clicks from here on
        _outsideClicks = null;
        _recordsGuards?.Dispose();
        _recordsGuards = null;
        _tray?.Dispose();
        _tray = null;
        _transition?.Dispose();
        _transition = null;
        _clockLifetime?.Dispose();
        _clockLifetime = null;
        _mediaLifetime?.Dispose();
        _mediaLifetime = null;
        _resetToasts?.Dispose();
        _resetToasts = null;
        _updatePresenter?.Dispose();
        _updatePresenter = null;
        _updatePrompt?.Dispose();
        _updatePrompt = null;
        _usageLifetime?.Dispose();
        _usageLifetime = null;
        _usage?.Dispose();
        _usage = null;
        _notesLifetime?.Dispose();
        _notesLifetime = null;
        _pomodoroPage?.Dispose();
        _pomodoroPage = null;
        SystemParameters.StaticPropertyChanged -= OnSystemParameterChanged;
        _activityCards?.Dispose();
        _pillDrop?.Dispose();
        _notices?.Dispose();
        _notices = null;
        _pillDrop = null;
        _activity?.Dispose();
        _mediaPill?.Dispose();
        _translate?.Dispose();
        _translationSettings?.Dispose();
        _openShortcutSettings?.Dispose();
        _opener?.Dispose();
        _activityCards = null;
        _activity = null;
        _records?.Dispose();
        _records = null;
        _notes?.Dispose();
        _notes = null;
        _lyricsLifetime?.Dispose();
        _lyricsLifetime = null;
        _lyrics?.Dispose();
        _lyrics = null;
        _media?.Dispose();
        _media = null;
        _converterBusy?.Dispose();
        _converterBusy = null;
        _converterGuards?.Dispose();
        _converterGuards = null;
        _converterQueue?.Dispose();
        _converterQueue = null;
        _converter?.Dispose();
        _converter = null;
        _system?.Dispose();
        _system = null;
        _brightnessLifetime?.Dispose();
        _brightnessLifetime = null;
        _brightness?.Dispose();
        _brightness = null;
        _brightnessWriter?.Dispose();
        _brightnessWriter = null;
        _shell?.Dispose();
        _shell = null;
        _eyes?.Dispose();
        _eyes = null;
        _position?.Dispose();
        _position = null;
        _instance?.Dispose();
        _instance = null;
        _log?.Write(new DiagnosticEvent(DiagnosticLevel.Information, "app.exit", "App", "Exit",
            Duration: _uptime.Elapsed));
        _theme?.Dispose();
        _theme = null;
        _glass?.Dispose();
        _glass = null;
        _capture?.Dispose(); // last: windows closing above stay hidden until they are gone
        _capture = null;
        _toastPresenter = null;
        _settingsService = null;
        CloseServices();
        _services = null;
        _log = null;
        _lifetime.Dispose();
        base.OnExit(e);
    }

    // Some services can only be closed asynchronously, and the container refuses to close those any other way. Nothing here comes back to this thread,
    // and the wait is bounded, so a service that hangs never keeps Lunar from closing.
    private void CloseServices()
    {
        if (_services is not { } services)
            return;
        try
        {
            if (!Task.Run(async () => await services.DisposeAsync()).Wait(TimeSpan.FromSeconds(5)))
                Trace.TraceWarning("Lunar's services did not close in time.");
        }
        catch (AggregateException ex)
        {
            Trace.TraceError("Lunar's services did not close: " + ex.InnerException?.GetType().Name); // the log is closed with them
        }
    }
}
