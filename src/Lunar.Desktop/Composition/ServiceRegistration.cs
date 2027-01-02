using Lunar.Application.Abstractions.Audio;
using Lunar.Application.Abstractions.Conversion;
using Lunar.Application.Abstractions.Diagnostics;
using Lunar.Application.Abstractions.Media;
using Lunar.Application.Abstractions.Notes;
using Lunar.Application.Abstractions.Settings;
using Lunar.Application.Abstractions.Shell;
using Lunar.Application.Abstractions.System;
using Lunar.Application.Abstractions.Updates;
using Lunar.Application.Abstractions.Usage;
using Lunar.Application.Conversion.UseCases;
using Lunar.Application.Focus;
using Lunar.Application.Media.UseCases;
using Lunar.Application.Notes;
using Lunar.Application.Recording;
using Lunar.Application.Settings;
using Lunar.Application.Shell.UseCases;
using Lunar.Application.Updates;
using Lunar.Application.Usage;
using Lunar.Conversion.Output;
using Lunar.Conversion.Pipeline;
using Lunar.Conversion.Planning;
using Lunar.Conversion.Providers;
using Lunar.Desktop.Features.Converter;
using Lunar.Desktop.Shell;
using Lunar.Domain.Updates;
using Lunar.Infrastructure.Focus;
using Lunar.Infrastructure.Logging;
using Lunar.Infrastructure.Notes;
using Lunar.Infrastructure.Recording;
using Lunar.Infrastructure.Settings;
using Lunar.Infrastructure.Startup;
using Lunar.Infrastructure.Updates;
using Lunar.Infrastructure.Usage;
using Lunar.Windows.Audio;
using Lunar.Windows.Bluetooth;
using Lunar.Windows.Display;
using Lunar.Windows.Environment;
using Lunar.Windows.Focus;
using Lunar.Windows.Media;
using Lunar.Windows.Network;
using Lunar.Windows.Pdf;
using Lunar.Windows.Security;
using Lunar.Windows.Shell;
using Lunar.Windows.Updates;
using Microsoft.Extensions.DependencyInjection;

namespace Lunar.Desktop.Composition;

/// <summary>
/// The single composition root. Concrete adapters are registered only here, by the tasks that create them.
/// </summary>
public static class ServiceRegistration
{
    /// <summary>Fixed identifier of the production single-instance scope (ADR-0008).</summary>
    internal const string InstanceName = "Lunar.Desktop.v1";

    /// <summary>
    /// The hold of ADR-0005: Word documents are converted with the user's own LibreOffice, but Lunar does not promise those routes until their fidelity
    /// has been checked on a real LibreOffice. While this is false the planner refuses every Word route, whether or not LibreOffice is installed.
    /// Switching it on is this one value, after that check and with the user's approval.
    /// </summary>
    internal const bool DocxRoutesEnabled = false;

    /// <summary>Where conversions make their private working folders: under the user's own profile, whose permissions keep them private.</summary>
    internal static string DefaultConversionWorkRoot { get; } = System.IO.Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Lunar", "Temp");

    /// <summary>
    /// Builds the container with scope and dependency validation so lifetime mistakes fail at startup.
    /// OS services are singletons disposed with the returned provider; use cases are transient.
    /// Registrations passed in <paramref name="configure"/> run last and override the defaults.
    /// </summary>
    public static ServiceProvider BuildServiceProvider(Action<IServiceCollection>? configure = null)
    {
        var services = new ServiceCollection();

        // Diagnostics are chosen when the logger is built: by the environment variable or by the saved setting (ADR-0016). It is read here once
        // and shared, so the Settings window can say whether the saved choice is already in use.
        var diagnostics = LoggingConfiguration.IsDiagnosticsRequested() || DiagnosticsPreference.IsEnabled();
        services.AddSingleton(new DiagnosticsRun(diagnostics));
        // Logging files are created lazily by the first resolve, not when the container is built.
        services.AddSingleton<SerilogDiagnosticLog>(_ => new SerilogDiagnosticLog(
            LoggingConfiguration.DefaultDirectory, diagnostics));
        services.AddSingleton<IDiagnosticLog>(sp => sp.GetRequiredService<SerilogDiagnosticLog>());
        services.AddSingleton<IInstanceCoordinator>(sp =>
            new SingleInstanceCoordinator(InstanceName, sp.GetRequiredService<IDiagnosticLog>()));

        // Presentation state is per window, so each window resolves its own state machine and view model.
        // One Windows clock serves both ports: plain local time (IClock) and time zone plus regional format (ILocaleClock).
        services.AddSingleton<WindowsClock>(sp => new WindowsClock(sp.GetRequiredService<IDiagnosticLog>()));
        services.AddSingleton<IClock>(sp => sp.GetRequiredService<WindowsClock>());
        services.AddSingleton<ILocaleClock>(sp => sp.GetRequiredService<WindowsClock>());
        services.AddTransient<TransitionIsland>(sp => new TransitionIsland(sp.GetRequiredService<IClock>()));
        services.AddTransient<IslandViewModel>(sp => new IslandViewModel(sp.GetRequiredService<TransitionIsland>()));

        services.AddSingleton<ISettingsRepository>(sp => new JsonSettingsRepository(null, sp.GetRequiredService<IDiagnosticLog>()));
        // The one writer of the settings and the announcer of changes (ADR-0016); the theme source tells when Windows changes light or dark.
        services.AddSingleton<SettingsService>(sp => new SettingsService(sp.GetRequiredService<ISettingsRepository>()));
        // Pomodoro (ADR-0023, BE-41/BE-42). Do Not Disturb is touched only while a session runs, or once at start to repair a crash.
        services.AddSingleton<IFocusModeControl, WindowsFocusModeControl>();
        services.AddSingleton<IFocusSessionMarker>(_ => new FileFocusSessionMarker());
        services.AddSingleton<PomodoroService>(sp => new PomodoroService(
            sp.GetRequiredService<IFocusModeControl>(),
            sp.GetRequiredService<IFocusSessionMarker>(),
            sp.GetRequiredService<SettingsService>(),
            sp.GetRequiredService<IClock>(),
            sp.GetRequiredService<IDiagnosticLog>()));

        // Windows notifications in the island (ADR-0045). Nothing is read before the feed starts; the hold has a marker file of its own.
        services.AddSingleton<INotificationFeed>(sp => new Lunar.Windows.Notifications.WindowsNotificationFeed(sp.GetRequiredService<IDiagnosticLog>()));
        services.AddSingleton<INotificationSound>(sp => new Lunar.Windows.Notifications.WindowsNotificationSound(sp.GetRequiredService<IDiagnosticLog>()));
        services.AddSingleton<IAppLauncher>(sp => new Lunar.Windows.Notifications.WindowsAppLauncher(sp.GetRequiredService<IDiagnosticLog>()));
        services.AddSingleton(sp => new Lunar.Application.Notifications.BannerHold(
            sp.GetRequiredService<IFocusModeControl>(),
            new FileFocusSessionMarker(fileName: FileFocusSessionMarker.BannersFileName),
            sp.GetRequiredService<PomodoroService>(),
            sp.GetRequiredService<IDiagnosticLog>()));

        // The Windows taskbar while the dock is on (ADR-0049). Nothing is touched before the dock is turned on, except to repair an unexpected stop.
        services.AddSingleton<ITaskbarControl>(sp => new Lunar.Windows.Shell.WindowsTaskbarControl(sp.GetRequiredService<IDiagnosticLog>()));
        services.AddSingleton<ITaskbarGuard>(_ => new Lunar.Windows.Shell.TaskbarGuardProcess(Environment.ProcessPath ?? string.Empty));
        services.AddSingleton(sp => new Lunar.Application.Dock.TaskbarHold(
            sp.GetRequiredService<ITaskbarControl>(),
            new FileFocusSessionMarker(fileName: FileFocusSessionMarker.TaskbarFileName),
            sp.GetRequiredService<ITaskbarGuard>(),
            Environment.ProcessId,
            sp.GetRequiredService<IDiagnosticLog>()));

        services.AddSingleton<IScreenBackdrop>(sp => new Lunar.Windows.Capture.ScreenBackdrop(sp.GetRequiredService<IDiagnosticLog>()));
        services.AddKeyedSingleton<IGlobalShortcut>("dock", (sp, _) => new Lunar.Windows.Shell.WindowsGlobalShortcut(sp.GetRequiredService<IDiagnosticLog>()));
        services.AddSingleton<IMemoryRelease, Lunar.Windows.Environment.WindowsMemoryRelease>();
        services.AddSingleton<IScreenStrip>(_ => new Lunar.Windows.Shell.WindowsScreenStrip());
        services.AddKeyedSingleton<IScreenStrip>("tray", (_, _) => new Lunar.Windows.Shell.WindowsScreenStrip()); // at the upper edge (ADR-0050)

        // The apps in the dock (ADR-0049). Nothing is followed or read before the dock is turned on.
        services.AddSingleton<IAppWindows>(sp => new Lunar.Windows.Dock.WindowsAppWindows(sp.GetRequiredService<IDiagnosticLog>()));
        services.AddSingleton<IAppCatalog>(sp => new Lunar.Windows.Dock.WindowsAppCatalog(sp.GetRequiredService<IAppLauncher>(), sp.GetRequiredService<IDiagnosticLog>()));
        services.AddSingleton<IShellPanels>(sp => new Lunar.Windows.Dock.WindowsShellPanels(sp.GetRequiredService<IDiagnosticLog>()));

        // The use of this PC for the floating tray (ADR-0049). Nothing is read before the tray shows it.
        services.AddSingleton<IPcLoadSource>(sp => new Lunar.Windows.Environment.WindowsPcLoadSource(sp.GetRequiredService<IDiagnosticLog>()));
        services.AddSingleton<IDownloadSource>(sp => new Lunar.Windows.Downloads.WindowsDownloadSource(sp.GetRequiredService<IDiagnosticLog>()));

        // Update check (ADR-0025, BE-44): one request to GitHub a day unless the user turned it off; nothing is downloaded or run until Install now.
        services.AddSingleton<IUpdateFeed>(sp => new GitHubReleaseFeed(sp.GetRequiredService<IDiagnosticLog>()));
        services.AddSingleton<IUpdateInstaller>(sp => new MsiUpdateInstaller(sp.GetRequiredService<IDiagnosticLog>()));
        services.AddSingleton<UpdateService>(sp => new UpdateService(
            sp.GetRequiredService<IUpdateFeed>(),
            sp.GetRequiredService<IUpdateInstaller>(),
            sp.GetRequiredService<SettingsService>(),
            AppVersion.From(typeof(ServiceRegistration).Assembly.GetName().Version ?? new Version(0, 0, 0)),
            sp.GetRequiredService<IDiagnosticLog>()));

        // Recorder (ADR-0022, BE-39/BE-40). Nothing opens a microphone until the user presses Record.
        services.AddSingleton<WindowsAudioInputCatalog>();
        services.AddSingleton<IAudioInputCatalog>(sp => sp.GetRequiredService<WindowsAudioInputCatalog>());
        services.AddSingleton<IVoiceCaptureEngine, WinRtVoiceCaptureEngine>();
        // Screen translation (ADR-0028, BE-47/48/49): a picture only when the user asks, Windows OCR on this PC, the user's own Azure key, a global shortcut.
        services.AddSingleton<Lunar.Application.Abstractions.Translate.IScreenCapture>(sp => new Lunar.Windows.Capture.GdiScreenCapture(sp.GetRequiredService<IDiagnosticLog>()));
        services.AddSingleton<Lunar.Application.Abstractions.Translate.IScreenTextReader>(sp => new Lunar.Windows.Ocr.WindowsScreenTextReader(sp.GetRequiredService<IDiagnosticLog>()));
        services.AddSingleton<Lunar.Application.Abstractions.Translate.ITextTranslator>(sp => new Lunar.Infrastructure.Translate.AzureTextTranslator(sp.GetRequiredService<IDiagnosticLog>()));
        services.AddSingleton<Lunar.Application.Abstractions.Translate.ITranslationKeyStore>(sp => new Lunar.Windows.Security.DpapiTranslationKeyStore(sp.GetRequiredService<IDiagnosticLog>()));
        services.AddSingleton<IGlobalShortcut>(sp => new Lunar.Windows.Shell.WindowsGlobalShortcut(sp.GetRequiredService<IDiagnosticLog>()));
        services.AddTransient<IForegroundReturn, Lunar.Windows.Shell.WindowsForegroundReturn>(); // the keyboard goes back to the app the user came from; each has its own
        // ADR-0032: opening the island has a shortcut of its own, so changing one never touches the other.
        services.AddSingleton(sp => new Lunar.Application.Shell.UseCases.OpenIslandShortcut(
            new Lunar.Windows.Shell.WindowsGlobalShortcut(sp.GetRequiredService<IDiagnosticLog>()), sp.GetRequiredService<SettingsService>(), log: sp.GetRequiredService<IDiagnosticLog>()));
        services.AddSingleton(sp => new Lunar.Application.Translate.ScreenTranslationService(
            sp.GetRequiredService<Lunar.Application.Abstractions.Translate.IScreenCapture>(),
            sp.GetRequiredService<Lunar.Application.Abstractions.Translate.IScreenTextReader>(),
            sp.GetRequiredService<Lunar.Application.Abstractions.Translate.ITextTranslator>(),
            sp.GetRequiredService<Lunar.Application.Abstractions.Translate.ITranslationKeyStore>(),
            sp.GetRequiredService<SettingsService>(),
            sp.GetRequiredService<IDiagnosticLog>()));
        // Media pill (ADR-0026, BE-45): a loopback meter of what Windows plays, started only while the pill is on screen.
        services.AddSingleton<IPlaybackLevelSource>(sp => new WasapiPlaybackLevelSource(sp.GetRequiredService<IDiagnosticLog>()));
        services.AddSingleton<IRecordingFiles>(_ => new RecordingFileStore());
        services.AddSingleton<RecordingService>(sp => new RecordingService(
            sp.GetRequiredService<IVoiceCaptureEngine>(),
            sp.GetRequiredService<IAudioInputCatalog>(),
            sp.GetRequiredService<IRecordingFiles>(),
            sp.GetRequiredService<SettingsService>(),
            sp.GetRequiredService<IClock>(),
            sp.GetRequiredService<IDiagnosticLog>()));

        // Notes (ADR-0020, BE-36): notes.json beside the settings, and the one writer of it. Nothing is read until the Notes page asks.
        services.AddSingleton<INotesRepository>(sp => new JsonNotesRepository(null, sp.GetRequiredService<IDiagnosticLog>()));
        services.AddSingleton<NotesService>(sp => new NotesService(sp.GetRequiredService<INotesRepository>(), TimeProvider.System, sp.GetRequiredService<IDiagnosticLog>()));
        services.AddSingleton<ISystemThemeSource>(sp => new WindowsThemeSource(sp.GetRequiredService<IDiagnosticLog>()));

        services.AddSingleton<IVolumeService>(sp => new CoreAudioVolumeService(sp.GetRequiredService<IDiagnosticLog>()));
        services.AddSingleton<IWifiService>(sp => new NativeWifiService(sp.GetRequiredService<IDiagnosticLog>()));
        services.AddSingleton<IBluetoothService>(sp => new WindowsBluetoothService(sp.GetRequiredService<IDiagnosticLog>()));
        // Media (BE-15..BE-18): one session service, and one of each use case so their ordering gates and the user's session pick are
        // shared by everything that shows or controls media. The service starts its Windows thread only when first resolved.
        services.AddSingleton<IMediaService>(sp => new GsmtcMediaService(sp.GetRequiredService<IDiagnosticLog>()));
        services.AddSingleton<MediaSessionTracker>(sp => new MediaSessionTracker(sp.GetRequiredService<IMediaService>()));
        services.AddSingleton<MediaTransport>(sp => new MediaTransport(sp.GetRequiredService<IMediaService>()));
        services.AddSingleton<SeekMedia>(sp => new SeekMedia(sp.GetRequiredService<IMediaService>()));
        // Lyrics (ADR-0046): the user's own files and what was kept earlier first; the service only after the user allowed it, once for each song.
        services.AddSingleton(_ => new Lunar.Infrastructure.Lyrics.FileLyricsCache());
        services.AddSingleton<Lunar.Application.Abstractions.Media.ILyricsCache>(sp => sp.GetRequiredService<Lunar.Infrastructure.Lyrics.FileLyricsCache>());
        services.AddSingleton<Lunar.Application.Abstractions.Media.ILyricsShifts>(sp => sp.GetRequiredService<Lunar.Infrastructure.Lyrics.FileLyricsCache>());
        services.AddSingleton(sp => new Lunar.Infrastructure.Lyrics.LrclibLyricsSource(sp.GetRequiredService<IDiagnosticLog>()));
        services.AddSingleton(sp => new Lunar.Application.Lyrics.LyricsService(
            new Lunar.Application.Lyrics.OfflineLyricsSource(
                new Lunar.Windows.Media.LocalLyricsSource(sp.GetRequiredService<IDiagnosticLog>()),
                sp.GetRequiredService<Lunar.Application.Abstractions.Media.ILyricsCache>()),
            new Lunar.Application.Lyrics.CachingLyricsSource(
                sp.GetRequiredService<Lunar.Infrastructure.Lyrics.LrclibLyricsSource>(),
                sp.GetRequiredService<Lunar.Application.Abstractions.Media.ILyricsCache>()),
            sp.GetRequiredService<SettingsService>(),
            sp.GetRequiredService<IDiagnosticLog>(),
            sp.GetRequiredService<Lunar.Application.Abstractions.Media.ILyricsShifts>()));
        // PDF pages to pictures (BE-24): the operating system's renderer behind the Application port; the conversion layer never sees it.
        services.AddSingleton<IPdfPageRasterizer>(sp => new WindowsPdfPageRasterizer(sp.GetRequiredService<IDiagnosticLog>()));
        // Conversion (BE-27): the planner, the providers, the output step and the orchestrator that joins them, behind the queue and the use
        // case the screens call. Word routes need the user's own LibreOffice and are held off by DocxRoutesEnabled (ADR-0005).
        services.AddSingleton<ILibreOfficeLocator, LibreOfficeLocator>();
        services.AddSingleton<IRendererAvailability>(sp => new LibreOfficeAvailability(sp.GetRequiredService<ILibreOfficeLocator>(), DocxRoutesEnabled));
        services.AddSingleton<IConversionPlanner>(sp => new ConversionPlanner(sp.GetRequiredService<IRendererAvailability>()));
        services.AddSingleton<ConversionOrchestrator>(sp => new ConversionOrchestrator(
            DefaultConversionWorkRoot,
            new ImageConversionProvider(sp.GetRequiredService<IDiagnosticLog>()),
            new PdfCreationProvider(sp.GetRequiredService<IDiagnosticLog>()),
            new DocxEmbeddingProvider(sp.GetRequiredService<IDiagnosticLog>()),
            new PdfRasterizationProvider(sp.GetRequiredService<IPdfPageRasterizer>(), sp.GetRequiredService<IDiagnosticLog>()),
            new LibreOfficeRendererProvider(sp.GetRequiredService<ILibreOfficeLocator>(), log: sp.GetRequiredService<IDiagnosticLog>()),
            new OutputCommitter(sp.GetRequiredService<IDiagnosticLog>()),
            sp.GetRequiredService<IDiagnosticLog>()));
        services.AddSingleton<IConversionQueue>(sp => new ConversionJobQueue(sp.GetRequiredService<ConversionOrchestrator>()));
        services.AddTransient<StartConversion>(sp => new StartConversion(sp.GetRequiredService<IConversionPlanner>(), sp.GetRequiredService<IConversionQueue>()));
        // Usage monitoring (ADR-0014, BE-31, BE-33): the token the user pasted (encrypted for this Windows user) and the source that reads the
        // account limits with it. Nothing here runs or touches the network until a screen asks; it is created on first use.
        services.AddSingleton<DpapiUsageTokenStore>(sp => new DpapiUsageTokenStore(sp.GetRequiredService<IDiagnosticLog>()));
        services.AddSingleton<IUsageTokenStore>(sp => sp.GetRequiredService<DpapiUsageTokenStore>());
        services.AddSingleton<IUsageCredentialSource>(sp => new ClaudeCodeCredentialSource(sp.GetRequiredService<IDiagnosticLog>()));
        services.AddSingleton<IUsageSource>(sp => new AnthropicUsageSource(sp.GetRequiredService<IUsageCredentialSource>(), sp.GetRequiredService<IDiagnosticLog>()));
        // The monitor that polls the source and announces resets (BE-32). Created on first use and idle until a screen calls Start.
        services.AddSingleton<UsageMonitor>(sp => new UsageMonitor(sp.GetRequiredService<IUsageSource>()));
        services.AddSingleton<IOutputRevealer>(sp => new WindowsOutputRevealer(sp.GetRequiredService<IDiagnosticLog>()));
        services.AddSingleton<IFilePicker, WindowsFilePicker>();
        services.AddSingleton<IFolderPicker, WindowsFolderPicker>();
        // Shared by the island, the dock and the tray; neither listens while none of them is there (FE-79).
        services.AddSingleton(sp => new Lunar.Application.Shell.SharedWindowEnvironment(() => new MonitorInfoProvider(sp.GetRequiredService<IDiagnosticLog>())));
        services.AddSingleton<IWindowEnvironment>(sp => sp.GetRequiredService<Lunar.Application.Shell.SharedWindowEnvironment>());
        services.AddSingleton<ISystemSettingsLauncher>(sp => new WindowsSettingsLauncher(sp.GetRequiredService<IDiagnosticLog>()));
        // Every Lunar window is hidden from screen sharing, screenshots and recordings, always (ADR-0019, BE-35, FE-30).
        services.AddSingleton<ICaptureExclusion>(sp => new WindowsCaptureExclusion(sp.GetRequiredService<IDiagnosticLog>()));
        // ADR-0048: the title bar of Settings and the introduction in the colour of the window.
        services.AddSingleton<IWindowFrame, Lunar.Windows.Shell.WindowsWindowFrame>();
        // ADR-0029: is Windows duplicating the screen (a projector in Duplicate mode); the island hides itself while it is.
        services.AddSingleton<IDisplayDuplication>(sp => new Lunar.Windows.Display.WindowsDisplayDuplication(sp.GetRequiredService<IDiagnosticLog>()));
        services.AddSingleton<IFullscreenMonitor>(sp => new Lunar.Application.Shell.SharedFullscreenMonitor(
            () => new Lunar.Windows.Display.WindowsFullscreenMonitor(sp.GetRequiredService<IDiagnosticLog>())));
        // ADR-0030: clicks elsewhere close the open island. Nothing listens until the island is open.
        services.AddSingleton<IPointerClickWatcher>(sp => new Lunar.Windows.Shell.WindowsPointerClickWatcher(sp.GetRequiredService<IDiagnosticLog>()));
        // Short notices (ADR-0038, BE-60): the charger, the battery and Bluetooth devices. Nothing listens until notices are on.
        services.AddKeyedTransient<IPointerClickWatcher>("tray", (sp, _) => new Lunar.Windows.Shell.WindowsPointerClickWatcher(sp.GetRequiredService<IDiagnosticLog>())); // only while a panel of the tray is open
        services.AddKeyedTransient<IPowerSource>("tray", (sp, _) => new Lunar.Windows.Power.WindowsPowerSource(sp.GetRequiredService<IDiagnosticLog>())); // the tray starts and stops its own
        services.AddSingleton<IPowerSource>(sp => new Lunar.Windows.Power.WindowsPowerSource(sp.GetRequiredService<IDiagnosticLog>()));
        services.AddTransient<IBluetoothDevices>(sp => new WindowsBluetoothDevices(sp.GetRequiredService<IDiagnosticLog>())); // the tray starts and stops its own
        services.AddSingleton<IWifiNetworks>(sp => new NativeWifiNetworks(sp.GetRequiredService<IDiagnosticLog>()));
        services.AddSingleton<IBluetoothConnections>(sp => new WindowsBluetoothConnections(sp.GetRequiredService<IDiagnosticLog>()));
        services.AddSingleton<Lunar.Application.Notices.NoticeMonitor>(sp => new Lunar.Application.Notices.NoticeMonitor(
            sp.GetRequiredService<IPowerSource>(), sp.GetRequiredService<IBluetoothConnections>(), TimeProvider.System, sp.GetRequiredService<IDiagnosticLog>()));
        // Display brightness (ADR-0021, BE-37): built-in panels through WMI, external monitors through DDC/CI. Idle until a screen asks.
        services.AddSingleton<IBrightnessService>(sp => new WindowsBrightnessService(sp.GetRequiredService<IDiagnosticLog>()));
        // Start with Windows (BE-29): the current user's Run entry for the running executable; nothing is registered until the user turns it on.
        services.AddSingleton<IStartupRegistration>(sp => new StartupRegistrationService(
            Environment.ProcessPath ?? string.Empty, sp.GetRequiredService<IDiagnosticLog>()));

        configure?.Invoke(services);
        return services.BuildServiceProvider(new ServiceProviderOptions
        {
            ValidateScopes = true,
            ValidateOnBuild = true
        });
    }

    /// <summary>
    /// The container of the island from being switched on to being switched off (FE-79). What the whole of Lunar uses is taken from
    /// <paramref name="shared"/> and outlives it; everything else is its own, so closing it leaves nothing of the island behind.
    /// </summary>
    internal static ServiceProvider BuildIslandServices(IServiceProvider shared, Action<IServiceCollection>? configure = null)
    {
        ArgumentNullException.ThrowIfNull(shared);
        return BuildServiceProvider(services =>
        {
            Share<IDiagnosticLog>(services, shared);
            Share<ISettingsRepository>(services, shared);
            Share<SettingsService>(services, shared);
            Share<ISystemThemeSource>(services, shared);
            Share<ICaptureExclusion>(services, shared);
            Share<IWindowEnvironment>(services, shared);
            Share<IFullscreenMonitor>(services, shared);
            Share<IScreenBackdrop>(services, shared);
            configure?.Invoke(services);
        });
    }

    // A container does not close an object that it was given.
    private static void Share<T>(IServiceCollection services, IServiceProvider shared)
        where T : class => services.AddSingleton(shared.GetRequiredService<T>());
}

/// <summary>Whether verbose diagnostics are on in this run (decided when the logger was built).</summary>
internal sealed record DiagnosticsRun(bool Enabled);
