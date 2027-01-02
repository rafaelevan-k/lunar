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
    private IslandSwitch<IslandPart>? _island;
    private TrayController? _tray;
    private Lunar.Application.Dock.TaskbarHold? _taskbarHold;
    private Lunar.Desktop.Glass.GlassPolicy? _glass;
    private Lunar.Desktop.Features.Dock.DockPart? _dock;
    private Lunar.Desktop.Features.Tray.TrayPart? _floatingTray;
    private Lunar.Desktop.Features.Translate.TranslationSettingsViewModel? _translationSettings;
    private Lunar.Desktop.Features.Translate.TranslateCoordinator? _translate;
    private OpenShortcutViewModel? _openShortcutSettings;
    private Lunar.Desktop.Features.Updates.UpdatePromptViewModel? _updatePrompt;
    private Lunar.Desktop.Features.Updates.UpdatePromptPresenter? _updatePresenter;
    private SettingsService? _settingsService;
    private ThemeApplier? _theme;
    private SettingsApplier? _settingsApplier;
    private SettingsWindowLauncher? _settingsWindow;
    private IntroductionLauncher? _introduction;
    private StartupSwitch? _startupSwitch;
    private CaptureExclusionGuard? _capture;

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

        // Before any window exists: Lunar's windows, tooltips, menus, pickers and message boxes are hidden from screen sharing (ADR-0019) as far as the
        // user wants it (ADR-0051).
        _capture = new CaptureExclusionGuard(_services.GetRequiredService<ICaptureExclusion>());
        _capture.Follow(_settingsService, toUi);
        _capture.StartWatching();
        _glass = new Lunar.Desktop.Glass.GlassPolicy(_services.GetRequiredService<ISystemThemeSource>(), toUi); // ADR-0049

        var motionOff = MotionPolicy.InterfaceMotionOff(settings.Appearance, SystemParameters.ClientAreaAnimation);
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
        // ADR-0049, FE-79: the island with all that is its own. It is on the screen when Start returns, unless it is off.
        _island = new IslandSwitch<IslandPart>(
            _settingsService,
            () => new IslandPart(_services!, _glass!, _capture!, _translate!, new IslandHost
            {
                Moved = ArrangeTrayLater,
                Changed = OnIslandChanged,
                WindowClosed = () => Shutdown(0),
                OpenSettings = category => _settingsWindow?.Show(category)
            }, toUi),
            () => _services is null ? Task.CompletedTask : IslandPart.RepairAsync(_services, _lifetime.Token),
            toUi,
            _log,
            GiveMemoryBack);
        _island.Switched += () =>
        {
            OnIslandChanged();
            _floatingTray?.Arrange();
        };
        _island.Start();
        // ADR-0025, FE-38: the new-version prompt, held back while a recording or a focus session shows in the island. After Install now has handed
        // over to Windows Installer, Lunar closes the usual way so its files can be replaced; the MSI starts it again.
        _updatePrompt = new Lunar.Desktop.Features.Updates.UpdatePromptViewModel(
            _services.GetRequiredService<Lunar.Application.Updates.UpdateService>(),
            toUi,
            () => _island?.Current is { } island ? island.IsBusy : IsScreenTaken(),
            () => Shutdown(0),
            _log);
        _settingsService.Changed += (_, _) => toUi(() => _updatePrompt?.Refresh()); // the Settings line follows the switch
        _updatePresenter = new Lunar.Desktop.Features.Updates.UpdatePromptPresenter(
            _updatePrompt, _services.GetRequiredService<IWindowEnvironment>(), settings.Island, motionOff, _log, _capture);
        // Settings: its own window from the tray, and every saved change takes effect at once (ADR-0016). The same Apply runs now for the saved values.
        // One Start with Windows switch shared by the Settings window and the tray, so both always show the same state (FE-26, BE-29).
        _startupSwitch = new StartupSwitch(_services.GetRequiredService<IStartupRegistration>(), _log);
        var openShortcut = _services.GetRequiredService<Lunar.Application.Shell.UseCases.OpenIslandShortcut>();
        openShortcut.Pressed += () => toUi(() => _island?.Current?.Toggle());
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
            _ => { },
            (island, off) =>
            {
                _island?.Current?.UpdatePlace(island, off);
                _updatePresenter?.Update(island, off);
            },
            off => _island?.Current?.SetInterfaceMotionOff(off),
            off => _island?.Current?.SetEyeMotionOff(off),
            folder => _island?.Current?.SetOutputFolder(folder));
        _settingsApplier.Apply(settings);
        _tray = new TrayController(OpenIsland, Shutdown, openSettings: _settingsWindow.Show, startup: _startupSwitch,
            translate: () => _ = _translate?.TriggerAsync());
        ShowHiddenReason();
        _ = _translate.StartAsync(); // registers the shortcut; a shortcut another app holds is said in Settings
        var shortcutReady = openShortcut.StartAsync(_lifetime.Token); // the same for the one that opens the island (ADR-0032)
        _instance.ActivationRequested += OnActivationRequested;
        _log.Write(new DiagnosticEvent(DiagnosticLevel.Information, "app.start.primary", "App", "Start"));

        // ADR-0039: only on the very first start, after the shortcut is known to work or not, because the introduction names it.
        if (IntroductionLauncher.IsFirstStart(loaded))
            _ = IntroduceAsync(shortcutReady);

        // The window is already on screen; the cards fill in as each reading arrives.
        await Task.WhenAll(
            _island.InitializeAsync(),
            RemoveLegacyUsageTokenAsync(),
            StartDockAsync(toUi));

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
        var displays = _services!.GetRequiredService<Lunar.Application.Shell.SharedWindowEnvironment>();
        _floatingTray = new Lunar.Desktop.Features.Tray.TrayPart(
            _settingsService!,
            _services!.GetRequiredService<IWindowEnvironment>(),
            _services!.GetRequiredService<IFullscreenMonitor>(),
            _services!.GetRequiredService<IScreenBackdrop>(),
            _glass!,
            _services!.GetRequiredKeyedService<IScreenStrip>("tray"),
            strip => displays.UpperStrip = strip,
            () => _services!.GetRequiredKeyedService<IPointerClickWatcher>("tray"),
            () => new Lunar.Desktop.Features.Tray.TrayViewModel(_settingsService!, _services!.GetRequiredService<ILocaleClock>(), _services!.GetRequiredService<IWifiService>(),
                _services!.GetRequiredKeyedService<IPowerSource>("tray"), TrayControls(toUi), _services!.GetRequiredService<IBluetoothDevices>(), _services!.GetRequiredService<IWifiNetworks>(),
                _services!.GetRequiredService<IDownloadSource>(), _services!.GetRequiredService<IShellPanels>(), _services!.GetRequiredService<ISystemSettingsLauncher>(),
                toUi, new DispatcherOneShotTimer(), new DispatcherOneShotTimer()),
            () => new Lunar.Desktop.Features.Tray.UsageViewModel(_services!.GetRequiredService<IPcLoadSource>(), toUi),
            () => (_taskbarHold?.IsHeld == true, taskbar.HidesItself() is { IsSuccess: true, Value: true }),
            _capture,
            toUi,
            _log)
        {
            OpenIsland = () => _island?.Current?.OpenArea(),
            IsLowerEdgeAway = () => dock.IsAway
        };
        dock.IsNeighbourInUse = () => _floatingTray?.HoldsLowerEdge == true;
        dock.EdgeChanged += () => _floatingTray?.Arrange();
        _floatingTray.Gone += GiveMemoryBack;
        dock.Gone += GiveMemoryBack;
        _floatingTray.WidthChanged += () => dock.Beside = _floatingTray?.BesideDock ?? 0;
        dock.TaskbarMoved += () => _floatingTray?.Arrange();
        _floatingTray.Start();
    }

    // Its own, so that it works without the island too.
    private Lunar.Desktop.Features.SystemControls.SystemPageViewModel TrayControls(Action<Action> toUi) => new(
        _services!.GetRequiredService<IVolumeService>(), _services!.GetRequiredService<IWifiService>(), _services!.GetRequiredService<IBluetoothService>(),
        _services!.GetRequiredService<ILocaleClock>(), _services!.GetRequiredService<ISystemSettingsLauncher>(), toUi, _log);

    // A part was switched off, and what it used is not needed any more.
    private void GiveMemoryBack() => IdleMemory.GiveBack(() => _services?.GetRequiredService<IMemoryRelease>().Release());

    // After the window of the island has its new size.
    private void ArrangeTrayLater() => Dispatcher.BeginInvoke(() => _floatingTray?.Arrange(), System.Windows.Threading.DispatcherPriority.Loaded);

    // ADR-0029, ADR-0031: while there is a reason to hide, the new-version prompt waits and the icon near the clock says why.
    private void OnIslandChanged()
    {
        _updatePrompt?.Refresh();
        ShowHiddenReason();
    }

    // The same two reasons, asked once, while there is no island that follows them.
    private bool IsScreenTaken()
    {
        if (_services is null)
            return false;
        if (_services.GetRequiredService<IDisplayDuplication>().IsDuplicating() is { IsSuccess: true, Value: true })
            return true;
        var displays = _services.GetRequiredService<IWindowEnvironment>().GetDisplays();
        return displays.IsSuccess && displays.Value.Any(d => _services.GetRequiredService<IFullscreenMonitor>().IsFullscreen(d.Id) is { IsSuccess: true, Value: true });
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

    private async Task<bool> ForgetLyricsAsync(CancellationToken ct)
    {
        if (_services is null)
            return false;
        var cleared = await _services.GetRequiredService<Lunar.Application.Abstractions.Media.ILyricsCache>().ClearAsync(ct);
        _island?.Current?.ForgetLyrics();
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

    // Raised on a thread-pool thread by the coordinator; the window must be touched on the Dispatcher.
    private void OnActivationRequested()
    {
        _log?.Write(new DiagnosticEvent(DiagnosticLevel.Debug, "app.activation.requested", "App", "Activate"));
        Dispatcher.BeginInvoke(OpenIsland);
    }

    private void ShowHiddenReason()
    {
        _tray?.SetIslandOff(_island?.Current is null);
        _tray?.SetHiddenForDuplicate(_island?.Current?.Hides(HideReason.Duplicated) == true);
        _tray?.SetHiddenForFullscreen(_island?.Current?.Hides(HideReason.Fullscreen) == true);
    }

    // The icon near the clock and a second launch (ADR-0031 §7). Without an island there is Settings, where it is switched on. UI thread only.
    private void OpenIsland()
    {
        if (_island?.Current is { } island)
            island.Open();
        else
            _settingsWindow?.Show(SettingsCategory.Island);
    }

    protected override void OnExit(ExitEventArgs e)
    {
        // The Windows taskbar comes back before anything else, also when Windows itself is closing (ADR-0049). Nothing here comes back to this thread.
        var taskbarBack = _taskbarHold is null ? Task.CompletedTask : Task.Run(_taskbarHold.ShutdownAsync);

        // The open note and a recording are saved and Do Not Disturb is put back before anything is torn down (ADR-0020, ADR-0022, ADR-0023). None of it comes
        // back to this thread, so waiting here cannot deadlock; each part is bounded, so nothing that is stuck keeps Lunar from closing.
        _island?.LetGoForExitAsync().Wait(TimeSpan.FromSeconds(15));
        taskbarBack.Wait(TimeSpan.FromSeconds(8)); // never fails; what is left the guard repairs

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
        _tray?.Dispose();
        _tray = null;
        _updatePresenter?.Dispose();
        _updatePresenter = null;
        _updatePrompt?.Dispose();
        _updatePrompt = null;
        var islandClosed = _island?.CloseForExitAsync() ?? Task.CompletedTask;
        _island = null;
        _translate?.Dispose();
        _translationSettings?.Dispose();
        _openShortcutSettings?.Dispose();
        islandClosed.Wait(TimeSpan.FromSeconds(6));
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
