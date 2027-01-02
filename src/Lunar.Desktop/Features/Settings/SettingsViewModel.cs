using System.ComponentModel;
using System.Windows.Input;
using Lunar.Application.Abstractions.Diagnostics;
using Lunar.Application.Abstractions.Settings;
using Lunar.Application.Abstractions.Shell;
using Lunar.Application.Settings;
using Lunar.Application.Settings.Models;
using Lunar.Application.Shell;
using Lunar.Desktop.Features.Converter;
using Lunar.Desktop.Features.Updates;
using Lunar.Desktop.Resources;
using Lunar.Desktop.Shell;
using Lunar.Domain.Shared;

namespace Lunar.Desktop.Features.Settings;

/// <summary>One choice in a group (a theme, a display): its words, whether it is the saved one, and what choosing it does.</summary>
public sealed record SettingsChoice(string Label, bool IsSelected, ICommand Command);

/// <summary>One island style in the picker (ADR-0027), with what its small picture shows.</summary>
public sealed record IslandStyleChoice(string Label, bool IsSelected, ICommand Command, bool IsNotch);

/// <summary>
/// The Settings window's state (FE-23, ADR-0016). It shows what is saved, never what was clicked: every control asks through a command, the
/// <see cref="SettingsService"/> saves, and the window changes only when the saved value does (so a failed save leaves everything as it was
/// and says so). It follows changes made elsewhere (the Usage switch, a reset). It touches no file, registry or window API: Start with
/// Windows goes through the shared <see cref="StartupSwitch"/>, which uses the Application port.
/// </summary>
public sealed class SettingsViewModel : INotifyPropertyChanged, IDisposable
{
    private const string Component = "SettingsWindow";
    internal const int OffsetStep = 4;

    private readonly SettingsService _settings;
    private readonly IWindowEnvironment _environment;
    private readonly IFolderPicker _folders;
    private readonly Action<Action> _post;
    private readonly IDiagnosticLog? _log;
    private readonly bool _diagnosticsInUse;
    private readonly StartupSwitch? _startup;
    private readonly CaptureExclusionGuard? _capture;
    private readonly UpdatePromptViewModel? _updates;
    private readonly CancellationTokenSource _lifetime = new();
    private readonly SettingLevel _dockTransparency;
    private readonly SettingLevel _trayTransparency;
    private readonly SettingLevel _islandTransparency;
    private IReadOnlyList<SettingsChoice> _trayCorners = [];
    private IReadOnlyList<SettingsChoice> _trayUsageCorners = [];

    private IReadOnlyList<SettingsChoice> _themes = [];
    private IReadOnlyList<IslandStyleChoice> _islandStyles = [];
    private IReadOnlyList<SettingsChoice> _islandSurfaces = [];
    private IReadOnlyList<SettingsChoice> _languages = [];
    private IReadOnlyList<SettingsChoice> _eyes = [];
    private IReadOnlyList<PageChoice> _pages = [];
    private readonly string _languageInUse = Strings.Culture.TwoLetterISOLanguageName;
    private IReadOnlyList<SettingsChoice> _monitors = [];
    private string? _problem;
    private string? _lyricsResult;
    private bool _noticeDismissed;
    private bool _confirmingReset;
    private readonly Lunar.Desktop.Glass.GlassPolicy? _glass;
    private bool _disposed;

    /// <param name="diagnosticsInUse">Whether verbose diagnostics are on in this run; the saved choice applies from the next start.</param>
    /// <param name="startup">The shared Start with Windows switch; null shows the row as unavailable.</param>
    /// <param name="capture">Whether Windows lets Lunar leave its windows out of screenshots (ADR-0019); null in tests only.</param>
    /// <param name="updates">The update line and its Install now (FE-38); null shows only the switch.</param>
    public SettingsViewModel(
        SettingsService settings,
        IWindowEnvironment environment,
        IFolderPicker folders,
        Action<Action> post,
        bool diagnosticsInUse,
        IDiagnosticLog? log = null,
        StartupSwitch? startup = null,
        CaptureExclusionGuard? capture = null,
        UpdatePromptViewModel? updates = null)
    {
        ArgumentNullException.ThrowIfNull(settings);
        ArgumentNullException.ThrowIfNull(environment);
        ArgumentNullException.ThrowIfNull(folders);
        ArgumentNullException.ThrowIfNull(post);
        _settings = settings;
        _environment = environment;
        _folders = folders;
        _post = post;
        _diagnosticsInUse = diagnosticsInUse;
        _log = log;
        _startup = startup;
        _capture = capture;
        _updates = updates;

        var lifetime = _lifetime.Token;
        ToggleReduceMotionCommand = Save(s => s with { Appearance = s.Appearance with { ReduceMotion = !s.Appearance.ReduceMotion } }, lifetime);
        ToggleAutoCollapseCommand = Save(s => s with { Appearance = s.Appearance with { AutoCollapse = !s.Appearance.AutoCollapse } }, lifetime);
        ToggleNoticesCommand = Save(s => s with { Notices = s.Notices with { Enabled = !s.Notices.Enabled } }, lifetime);
        ToggleLevelNoticesCommand = Save(s => s with { Notices = s.Notices with { Levels = !s.Notices.Levels } }, lifetime, () => NoticesOn);
        ToggleNotificationsCommand = Save(s => s with { Notifications = s.Notifications with { Enabled = !s.Notifications.Enabled } }, lifetime);
        ToggleHideBannersCommand = Save(s => s with { Notifications = s.Notifications with { HideBanners = !s.Notifications.HideBanners } }, lifetime, () => NotificationsOn);
        ToggleNotificationContentCommand = Save(s => s with { Notifications = s.Notifications with { ShowContent = !s.Notifications.ShowContent } }, lifetime, () => NotificationsOn);
        ToggleMusicColorsCommand = Save(s => s with { Appearance = s.Appearance with { MusicColors = !s.Appearance.MusicColors } }, lifetime);
        ToggleLyricsCommand = Save(s => s with { Media = s.Media with { LyricsAllowed = !s.Media.LyricsAllowed } }, lifetime);
        ForgetLyricsCommand = new AsyncRelayCommand(ForgetLyricsAsync, () => CanForgetLyrics, OnFault, lifetime);
        ToggleHideInFullscreenCommand = Save(s => s with { Island = s.Island with { HideInFullscreen = !s.Island.HideInFullscreen } }, lifetime);
        ToggleActivityCardCommand = Save(s => s with { Island = s.Island with { ActivityCard = !s.Island.ActivityCard } }, lifetime);
        ToggleEyesCommand = Save(s => s with { Appearance = s.Appearance with { EyeAnimationEnabled = !s.Appearance.EyeAnimationEnabled } }, lifetime);
        ToggleDiagnosticsCommand = Save(s => s with { Privacy = s.Privacy with { DiagnosticsEnabled = !s.Privacy.DiagnosticsEnabled } }, lifetime);
        ToggleUpdatesCommand = Save(s => s with { Updates = s.Updates with { Check = !s.Updates.Check } }, lifetime);
        ToggleMediaPillCommand = Save(s => s with { Media = s.Media with { ShowInPill = !s.Media.ShowInPill } }, lifetime);
        ToggleHideWhenDuplicatedCommand = Save(s => s with { Privacy = s.Privacy with { HideWhenDuplicated = !s.Privacy.HideWhenDuplicated } }, lifetime);
        ToggleHideInScreenshotsCommand = Save(s => s with { Privacy = s.Privacy with { HideInScreenshots = !s.Privacy.HideInScreenshots } }, lifetime);
        ToggleIslandCommand = Save(s => s with { Island = s.Island with { Enabled = !s.Island.Enabled } }, lifetime);
        ToggleDockCommand = Save(s => s with { Dock = s.Dock with { Enabled = !s.Dock.Enabled } }, lifetime);
        ToggleDockMagnifyCommand = Save(s => s with { Dock = s.Dock with { Magnify = !s.Dock.Magnify } }, lifetime);
        ToggleTrayCommand = Save(s => s with { Tray = s.Tray with { Enabled = !s.Tray.Enabled } }, lifetime);
        ToggleTrayUsageCommand = Save(s => s with { Tray = s.Tray with { Usage = !s.Tray.Usage } }, lifetime);
        ToggleTrayBrowsersCommand = Save(s => s with { Tray = s.Tray with { BrowserDownloads = !s.Tray.BrowserDownloads } }, lifetime);
        ToggleTraySteamCommand = Save(s => s with { Tray = s.Tray with { SteamDownloads = !s.Tray.SteamDownloads } }, lifetime);
        _islandTransparency = Level(s => s.Appearance.IslandTransparency, (s, value) => s with { Appearance = s.Appearance with { IslandTransparency = value } });
        _trayTransparency = Level(s => s.Tray.Transparency, (s, value) => s with { Tray = s.Tray with { Transparency = value } });
        _dockTransparency = Level(s => s.Dock.Transparency, (s, value) => s with { Dock = s.Dock with { Transparency = value } });
        OffsetUpCommand = Save(
            s => s with { Island = s.Island with { TopOffsetDip = Math.Min(SettingsRules.MaxTopOffsetDip, s.Island.TopOffsetDip + OffsetStep) } },
            lifetime,
            () => TopOffset < SettingsRules.MaxTopOffsetDip && !OffsetIgnored && IslandOn);
        OffsetDownCommand = Save(
            s => s with { Island = s.Island with { TopOffsetDip = Math.Max(SettingsRules.MinTopOffsetDip, s.Island.TopOffsetDip - OffsetStep) } },
            lifetime,
            () => TopOffset > SettingsRules.MinTopOffsetDip && !OffsetIgnored && IslandOn);
        ChooseFolderCommand = new AsyncRelayCommand(ChooseFolderAsync, () => !IsReadOnly, OnFault, lifetime);
        ClearFolderCommand = Save(s => s with { Conversion = s.Conversion with { OutputDirectory = null } }, lifetime, () => HasOutputFolder);
        AskResetCommand = new RelayCommand(() =>
        {
            _confirmingReset = true;
            Changed();
        }, () => !IsReadOnly);
        CancelResetCommand = new RelayCommand(() =>
        {
            _confirmingReset = false;
            Changed();
        });
        ConfirmResetCommand = new AsyncRelayCommand(ResetAsync, () => !IsReadOnly, OnFault, lifetime);
        DismissNoticeCommand = new RelayCommand(() =>
        {
            _noticeDismissed = true;
            Changed();
        });
        ToggleStartupCommand = new RelayCommand(ToggleStartup, () => StartupAvailable);

        _settings.Changed += OnSettingsChanged;
        if (_startup is not null)
            _startup.Changed += OnStartupChanged;
        if (_capture is not null)
            _capture.Changed += OnCaptureChanged;
        Rebuild();
    }

    public event PropertyChangedEventHandler? PropertyChanged;

    // ---- what the window shows --------------------------------------------------------------------------------------

    /// <summary>True when the settings file comes from a newer Lunar: everything is shown and nothing can be changed.</summary>
    public bool IsReadOnly => _settings.IsReadOnly;

    public bool IsEditable => !IsReadOnly;

    /// <summary>A repair made at start-up, dismissible; null when nothing was repaired or the user closed it.</summary>
    public string? Notice => _noticeDismissed ? null : SettingsText.Recovery(_settings.Recovery);

    public bool HasNotice => Notice is not null;

    /// <summary>Why the last change did not happen, or null.</summary>
    public string? Problem => _problem;

    public bool HasProblem => _problem is not null;

    /// <summary>What the live picture of the island shows (FE-69).</summary>
    internal AppearanceSettings Look => _settings.Current.Appearance;

    public bool ReduceMotion => _settings.Current.Appearance.ReduceMotion;

    /// <summary>The open island closes on a click somewhere else (ADR-0030). On by default.</summary>
    public bool AutoCollapse => _settings.Current.Appearance.AutoCollapse;

    /// <summary>Short notices in the closed island (ADR-0038).</summary>
    public bool NoticesOn => _settings.Current.Notices.Enabled;

    /// <summary>Volume and brightness too; only with <see cref="NoticesOn"/>.</summary>
    public bool LevelNotices => _settings.Current.Notices.Levels;

    /// <summary>Windows' notifications in the island (ADR-0045).</summary>
    public bool NotificationsOn => _settings.Current.Notifications.Enabled;

    /// <summary>Windows' own banners are paused while Lunar runs; only with <see cref="NotificationsOn"/>.</summary>
    public bool HideBanners => _settings.Current.Notifications.HideBanners;

    /// <summary>The title and the text are shown, not only the app.</summary>
    public bool NotificationContent => _settings.Current.Notifications.ShowContent;

    /// <summary>The open island takes the colour of the music (ADR-0044).</summary>
    public bool MusicColors => _settings.Current.Appearance.MusicColors;

    /// <summary>Lyrics that are not on this PC may be looked up online (ADR-0046). Off until the user allows it.</summary>
    public bool LyricsAllowed => _settings.Current.Media.LyricsAllowed;

    /// <summary>Removes the lyrics kept on this PC and says whether that worked; null when it is not wired in.</summary>
    public Func<CancellationToken, Task<bool>>? ForgetLyrics { get; init; }

    public bool CanForgetLyrics => ForgetLyrics is not null;

    /// <summary>What the last removal did, or null.</summary>
    public string? LyricsResult => _lyricsResult;

    public bool HasLyricsResult => _lyricsResult is not null;

    /// <summary>The island hides while an app fills its display (ADR-0031).</summary>
    public bool HideInFullscreen => _settings.Current.Island.HideInFullscreen;

    /// <summary>A click on a running activity opens its small card (ADR-0036).</summary>
    public bool ActivityCard => _settings.Current.Island.ActivityCard;

    /// <summary>The island is there at all (ADR-0049). On by default.</summary>
    public bool IslandOn => _settings.Current.Island.Enabled;

    /// <summary>The dock at the lower edge takes the place of the Windows taskbar (ADR-0049). Off by default.</summary>
    public bool DockOn => _settings.Current.Dock.Enabled;

    public bool DockMagnifies => _settings.Current.Dock.Magnify;

    /// <summary>How clear the glass of the dock is, in percent. Saved while the slider moves.</summary>
    public double DockTransparency
    {
        get => _dockTransparency.Value;
        set => _dockTransparency.Ask(value);
    }

    public string DockTransparencyText => SettingsText.Percent(_dockTransparency.Value);

    public bool TrayOn => _settings.Current.Tray.Enabled;

    public bool TrayShowsUsage => _settings.Current.Tray.Usage;

    public bool TrayShowsBrowsers => _settings.Current.Tray.BrowserDownloads;

    public bool TrayShowsSteam => _settings.Current.Tray.SteamDownloads;

    /// <summary>The corners the tray can be in (ADR-0049).</summary>
    public IReadOnlyList<SettingsChoice> TrayCorners => _trayCorners;

    /// <summary>The same for the panel with RAM, CPU and GPU (ADR-0050).</summary>
    public IReadOnlyList<SettingsChoice> TrayUsageCorners => _trayUsageCorners;

    /// <summary>How clear the glass of the tray is, in percent. Saved while the slider moves.</summary>
    public double TrayTransparency
    {
        get => _trayTransparency.Value;
        set => _trayTransparency.Ask(value);
    }

    public string TrayTransparencyText => SettingsText.Percent(_trayTransparency.Value);

    /// <summary>Why glass is solid now although a transparency is chosen; null when it is glass. Set by whoever knows the state of Windows.</summary>
    internal Lunar.Desktop.Glass.GlassPolicy? Glass
    {
        get => _glass;
        init
        {
            _glass = value;
            if (_glass is not null)
                _glass.Changed += Changed;
        }
    }

    /// <summary>Glass is drawn solid at this moment, so the sliders change nothing.</summary>
    public bool GlassIsSolid => _glass?.IsSolid == true;

    public bool EyeAnimationEnabled => _settings.Current.Appearance.EyeAnimationEnabled;

    public bool DiagnosticsEnabled => _settings.Current.Privacy.DiagnosticsEnabled;

    /// <summary>Lunar asks GitHub once a day for a newer version (ADR-0025).</summary>
    public bool UpdatesEnabled => _settings.Current.Updates.Check;

    /// <summary>The collapsed island shows the playing track (ADR-0026).</summary>
    public bool MediaPillEnabled => _settings.Current.Media.ShowInPill;

    /// <summary>The island hides itself while the screen is duplicated (ADR-0029). On by default.</summary>
    public bool HideWhenDuplicated => _settings.Current.Privacy.HideWhenDuplicated;

    /// <summary>The island and Lunar's other windows are left out of screenshots, recordings and screen sharing (ADR-0051). On by default.</summary>
    public bool HideInScreenshots => _settings.Current.Privacy.HideInScreenshots;

    /// <summary>The update line and its buttons (FE-38), shared with the pop-up; null in tests that do not need it.</summary>
    public UpdatePromptViewModel? Updates => _updates;

    public bool HasUpdates => _updates is not null;

    /// <summary>The Translation card (ADR-0028), when screen translation is wired in.</summary>
    public Lunar.Desktop.Features.Translate.TranslationSettingsViewModel? Translation { get; init; }

    public bool HasTranslation => Translation is not null;

    /// <summary>The shortcut that opens the island (ADR-0032), when it is wired in.</summary>
    public OpenShortcutViewModel? OpenShortcut { get; init; }

    public bool HasOpenShortcut => OpenShortcut is not null;

    /// <summary>Opens the introduction again (ADR-0039), when it is wired in.</summary>
    public ICommand? ShowIntroductionCommand { get; init; }

    public bool HasIntroduction => ShowIntroductionCommand is not null;

    /// <summary>True when the saved diagnostics choice is not what this run is using yet.</summary>
    public bool DiagnosticsNeedsRestart => DiagnosticsEnabled != _diagnosticsInUse;

    /// <summary>True when Lunar can register itself to start with Windows from where it runs.</summary>
    public bool StartupAvailable => _startup?.IsAvailable == true;

    /// <summary>True when Windows will start Lunar at sign-in (read from Windows, not from the settings file).</summary>
    public bool StartupEnabled => _startup?.IsOn == true;

    /// <summary>What the Start with Windows row says under its title.</summary>
    public string StartupHint => SettingsText.Startup(StartupAvailable, StartupEnabled);

    /// <summary>Windows did not let Lunar leave its windows out, although the user wants it (ADR-0019).</summary>
    public bool ScreenSharingRefused => HideInScreenshots && _capture?.IsRefused == true;

    public IReadOnlyList<SettingsChoice> Themes => _themes;

    /// <summary>Pill or Notch (ADR-0027).</summary>
    public IReadOnlyList<IslandStyleChoice> IslandStyles => _islandStyles;

    /// <summary>Black or glass (FE-78, ADR-0049).</summary>
    public IReadOnlyList<SettingsChoice> IslandSurfaces => _islandSurfaces;

    public bool IslandIsGlass => _settings.Current.Appearance.IslandSurface == IslandSurface.Glass;

    /// <summary>The island's slider has an effect: it is glass and the settings can be saved.</summary>
    public bool CanSetIslandTransparency => IslandIsGlass && IsEditable;

    /// <summary>Glass is chosen for the island but Windows does not let Lunar draw it now.</summary>
    public bool IslandGlassIsSolid => IslandIsGlass && GlassIsSolid;

    /// <summary>How clear the glass of the island is, in percent. Saved while the slider moves.</summary>
    public double IslandTransparency
    {
        get => _islandTransparency.Value;
        set => _islandTransparency.Ask(value);
    }

    public string IslandTransparencyText => SettingsText.Percent(_islandTransparency.Value);

    /// <summary>The island's pages in the user's order (ADR-0041).</summary>
    public IReadOnlyList<PageChoice> Pages => _pages;

    /// <summary>When the eyes are shown (ADR-0043).</summary>
    public IReadOnlyList<SettingsChoice> Eyes => _eyes;

    /// <summary>The eyes are never shown (ADR-0043).</summary>
    public bool EyesNever => _settings.Current.Appearance.Eyes == EyesVisibility.Never;

    /// <summary>The Notch sits at the top edge, so the distance setting is kept but does not apply (ADR-0027 §2).</summary>
    public bool OffsetIgnored => _settings.Current.Appearance.IslandStyle == IslandStyle.Notch;

    /// <summary>The language choices (ADR-0017): follow Windows, English, Bahasa Indonesia.</summary>
    public IReadOnlyList<SettingsChoice> Languages => _languages;

    /// <summary>True when the saved language is not the one this run is showing (it applies at the next start).</summary>
    public bool LanguageNeedsRestart =>
        Strings.Resolve(_settings.Current.Locale ?? Strings.FromWindows(System.Globalization.CultureInfo.CurrentUICulture)) != _languageInUse;

    public IReadOnlyList<SettingsChoice> Monitors => _monitors;

    /// <summary>More than one display is connected; the first choice is "the main one".</summary>
    public bool HasSeveralDisplays => _monitors.Count > 2;

    public int TopOffset => _settings.Current.Island.TopOffsetDip;

    public string TopOffsetText => SettingsText.Offset(TopOffset);

    public bool HasOutputFolder => _settings.Current.Conversion.OutputDirectory is not null;

    public string OutputFolderText => _settings.Current.Conversion.OutputDirectory ?? SettingsText.FolderDefault;

    public bool IsConfirmingReset => _confirmingReset && !IsReadOnly;

    public bool IsNotConfirmingReset => !IsConfirmingReset;

    public ICommand ToggleReduceMotionCommand { get; }

    public ICommand ToggleAutoCollapseCommand { get; }

    public ICommand ToggleIslandCommand { get; }

    public ICommand ToggleDockCommand { get; }

    public ICommand ToggleDockMagnifyCommand { get; }

    public ICommand ToggleTrayCommand { get; }

    public ICommand ToggleTrayUsageCommand { get; }

    public ICommand ToggleTrayBrowsersCommand { get; }

    public ICommand ToggleTraySteamCommand { get; }

    public ICommand ToggleHideInFullscreenCommand { get; }

    public ICommand ToggleNoticesCommand { get; }

    public ICommand ToggleLevelNoticesCommand { get; }

    public ICommand ToggleNotificationsCommand { get; }

    public ICommand ToggleHideBannersCommand { get; }

    public ICommand ToggleNotificationContentCommand { get; }

    public ICommand ToggleMusicColorsCommand { get; }

    public ICommand ToggleLyricsCommand { get; }

    public ICommand ForgetLyricsCommand { get; }

    public ICommand ToggleActivityCardCommand { get; }

    public ICommand ToggleEyesCommand { get; }

    public ICommand ToggleDiagnosticsCommand { get; }

    public ICommand ToggleUpdatesCommand { get; }

    public ICommand ToggleMediaPillCommand { get; }

    public ICommand ToggleHideWhenDuplicatedCommand { get; }

    public ICommand ToggleHideInScreenshotsCommand { get; }

    public ICommand OffsetUpCommand { get; }

    public ICommand OffsetDownCommand { get; }

    public ICommand ChooseFolderCommand { get; }

    public ICommand ClearFolderCommand { get; }

    public ICommand AskResetCommand { get; }

    public ICommand CancelResetCommand { get; }

    public ICommand ConfirmResetCommand { get; }

    public ICommand DismissNoticeCommand { get; }

    public ICommand ToggleStartupCommand { get; }

    /// <summary>
    /// The displays may have changed (one plugged in, one removed) and Start with Windows may have been switched in Task Manager; both are
    /// read again. UI thread only.
    /// </summary>
    public void RefreshDisplays()
    {
        if (_disposed)
            return;
        _startup?.Refresh();
        Rebuild();
        Changed();
    }

    public void Dispose()
    {
        if (_disposed)
            return;
        _disposed = true;
        _settings.Changed -= OnSettingsChanged;
        if (_startup is not null)
            _startup.Changed -= OnStartupChanged;
        if (_capture is not null)
            _capture.Changed -= OnCaptureChanged;
        if (_glass is not null)
            _glass.Changed -= Changed;
        _lifetime.Cancel();
        _lifetime.Dispose();
    }

    // ---- actions ----------------------------------------------------------------------------------------------------

    private AsyncRelayCommand Save(Func<LunarSettings, LunarSettings> change, CancellationToken lifetime, Func<bool>? canExecute = null) =>
        new(ct => SaveAsync(change, ct), () => !IsReadOnly && (canExecute?.Invoke() ?? true), OnFault, lifetime);

    private SettingLevel Level(Func<LunarSettings, int> read, Func<LunarSettings, int, LunarSettings> write) =>
        new(_settings, read, write, SettingsRules.MinTransparency, SettingsRules.MaxTransparency, OnLevelSaved, _lifetime.Token);

    private void OnLevelSaved(Result saved) => _post(() =>
    {
        if (_disposed)
            return;
        if (saved.IsFailure)
            Fail(saved.Error!.Code);
        else
            _problem = null;
        Changed();
    });

    private async Task ForgetLyricsAsync(CancellationToken ct)
    {
        if (ForgetLyrics is not { } forget)
            return;
        _lyricsResult = Strings.Get(await forget(ct) ? "Settings.LyricsForgotten" : "Settings.LyricsForgetFailed");
        Changed();
    }

    private async Task SaveAsync(Func<LunarSettings, LunarSettings> change, CancellationToken ct)
    {
        var saved = await _settings.UpdateAsync(change, ct);
        if (saved.IsFailure && !saved.IsCancelled)
            Fail(saved.Error!.Code);
        else
            _problem = null;

        // Rebuilt even after a failure, so a choice the user clicked but that was not saved goes back to the saved one.
        _post(() =>
        {
            if (_disposed)
                return;
            Rebuild();
            Changed();
        });
    }

    private async Task ChooseFolderAsync(CancellationToken ct)
    {
        var path = _folders.PickFolder(); // modal, on the UI thread, writes nothing
        if (path is null)
            return;
        if (!IsLocalAbsolute(path))
        {
            _problem = SettingsText.FolderRejected;
            Changed();
            return;
        }

        await SaveAsync(s => s with { Conversion = s.Conversion with { OutputDirectory = path } }, ct);
    }

    private void ToggleStartup()
    {
        if (_startup is null)
            return;
        var result = _startup.Toggle(); // fast and synchronous: one registry value
        _problem = result.IsFailure ? SettingsText.StartupFailed : null;
        Changed();
    }

    private async Task ResetAsync(CancellationToken ct)
    {
        _confirmingReset = false;
        await SaveAsync(_ => LunarSettings.Defaults, ct);
    }

    private static bool IsLocalAbsolute(string path)
    {
        if (path.StartsWith(@"\\", StringComparison.Ordinal) || path.StartsWith("//", StringComparison.Ordinal))
            return false;
        try
        {
            return System.IO.Path.IsPathFullyQualified(path) && path.IndexOfAny(System.IO.Path.GetInvalidPathChars()) < 0 && path.Length <= SettingsRules.MaxPathLength;
        }
        catch (ArgumentException)
        {
            return false;
        }
    }

    private void Fail(ErrorCode code)
    {
        Log(DiagnosticLevel.Warning, "settings.save.failed", "Save", code);
        _problem = _settings.IsReadOnly ? SettingsText.ReadOnly : SettingsText.SaveFailed;
    }

    // ---- following the saved settings -------------------------------------------------------------------------------

    // Raised on the UI thread by the shared switch (this window or the tray changed it, or it was read again).
    private void OnStartupChanged(object? sender, EventArgs e)
    {
        if (!_disposed)
            Changed();
    }

    // The guard lives on the UI thread, like this view model.
    private void OnCaptureChanged()
    {
        if (!_disposed)
            Changed();
    }

    // Raised on whatever thread finished the save.
    private void OnSettingsChanged(object? sender, SettingsChangedEventArgs e) => _post(() =>
    {
        if (_disposed)
            return;
        Rebuild();
        Changed();
    });

    private IslandStyleChoice Style(string label, IslandStyle style, LunarSettings current) =>
        new(label, current.Appearance.IslandStyle == style,
            Save(s => s with { Appearance = s.Appearance with { IslandStyle = style } }, _lifetime.Token), style == IslandStyle.Notch);

    private SettingsChoice Surface(string label, IslandSurface surface, LunarSettings current) =>
        new(label, current.Appearance.IslandSurface == surface, Save(s => s with { Appearance = s.Appearance with { IslandSurface = surface } }, _lifetime.Token));

    private void Rebuild()
    {
        var current = _settings.Current;
        _themes =
        [
            Theme(Strings.Get("Settings.ThemeMatch"), ThemePreference.System, current),
            Theme(Strings.Get("Settings.ThemeDark"), ThemePreference.Dark, current),
            Theme(Strings.Get("Settings.ThemeLight"), ThemePreference.Light, current)
        ];
        _islandStyles =
        [
            Style(Strings.Get("Settings.StylePill"), IslandStyle.Pill, current),
            Style(Strings.Get("Settings.StyleNotch"), IslandStyle.Notch, current)
        ];
        _islandSurfaces =
        [
            Surface(Strings.Get("Settings.SurfaceBlack"), IslandSurface.Black, current),
            Surface(Strings.Get("Settings.SurfaceGlass"), IslandSurface.Glass, current)
        ];
        _trayCorners =
        [
            TrayCornerChoice(Strings.Get("Settings.TrayLowerRight"), TrayCorner.LowerRight, current),
            TrayCornerChoice(Strings.Get("Settings.TrayUpperRight"), TrayCorner.UpperRight, current)
        ];
        _trayUsageCorners =
        [
            UsageCornerChoice(Strings.Get("Settings.TrayLowerRight"), TrayCorner.LowerRight, current),
            UsageCornerChoice(Strings.Get("Settings.TrayUpperRight"), TrayCorner.UpperRight, current)
        ];
        _eyes =
        [
            EyesChoice(Strings.Get("Settings.EyesWhileClosed"), EyesVisibility.WhileClosed, current),
            EyesChoice(Strings.Get("Settings.EyesAlways"), EyesVisibility.Always, current),
            EyesChoice(Strings.Get("Settings.EyesNever"), EyesVisibility.Never, current)
        ];
        _languages =
        [
            Language(Strings.Get("Settings.LanguageMatch"), null, current),
            Language(Strings.Get("Settings.LanguageEn"), "en", current),
            Language(Strings.Get("Settings.LanguageId"), "id", current)
        ];
        _pages = BuildPages(current);
        _monitors = BuildMonitors(current.Island.PreferredMonitorId);
    }

    private static PageLayout LayoutOf(LunarSettings settings) => PageLayout.Parse(settings.Island.Pages, settings.Island.HiddenPages);

    private IReadOnlyList<PageChoice> BuildPages(LunarSettings current)
    {
        var layout = LayoutOf(current);
        return [.. layout.All.Select(page =>
        {
            var label = SettingsText.Page(page);
            return new PageChoice(
                page, label, layout.IsVisible(page),
                Arrange(l => l.Show(page, !l.IsVisible(page))),
                Arrange(l => l.Move(page, -1)),
                Arrange(l => l.Move(page, 1)),
                Strings.Format("Settings.PageUp", label), Strings.Format("Settings.PageDown", label), Strings.Format("Settings.PageShow", label));
        })];

        // A button that would change nothing is off: the ends of the list and the last visible page.
        AsyncRelayCommand Arrange(Func<PageLayout, PageLayout> change) =>
            Save(s => s with { Island = With(s.Island, change(LayoutOf(s))) }, _lifetime.Token, () => !ReferenceEquals(change(layout), layout));
    }

    private static IslandSettings With(IslandSettings island, PageLayout layout) => island with { Pages = layout.Order, HiddenPages = layout.Hidden };

    private SettingsChoice TrayCornerChoice(string label, TrayCorner value, LunarSettings current) =>
        new(label, current.Tray.Corner == value, Save(s => s with { Tray = s.Tray with { Corner = value } }, _lifetime.Token));

    private SettingsChoice UsageCornerChoice(string label, TrayCorner value, LunarSettings current) =>
        new(label, current.Tray.UsageCorner == value, Save(s => s with { Tray = s.Tray with { UsageCorner = value } }, _lifetime.Token));

    private SettingsChoice EyesChoice(string label, EyesVisibility value, LunarSettings current) =>
        new(label, current.Appearance.Eyes == value, Save(s => s with { Appearance = s.Appearance with { Eyes = value } }, _lifetime.Token));

    private SettingsChoice Language(string label, string? tag, LunarSettings current) =>
        new(label, tag is null ? current.Locale is null : current.Locale is not null && Strings.Resolve(current.Locale) == tag,
            Save(s => s with { Locale = tag }, _lifetime.Token));

    private SettingsChoice Theme(string label, ThemePreference value, LunarSettings current) =>
        new(label, current.Appearance.Theme == value, Save(s => s with { Appearance = s.Appearance with { Theme = value } }, _lifetime.Token));

    private IReadOnlyList<SettingsChoice> BuildMonitors(string? savedId)
    {
        var list = new List<SettingsChoice>();
        var displays = _environment.GetDisplays();
        var known = displays.IsSuccess ? displays.Value : [];
        var savedIsPresent = savedId is not null && known.Any(d => string.Equals(d.Id, savedId, StringComparison.OrdinalIgnoreCase));

        list.Add(Monitor(SettingsText.MainDisplay, null, selected: savedId is null));
        for (var i = 0; i < known.Count; i++)
        {
            var display = known[i];
            list.Add(Monitor(SettingsText.Monitor(i + 1, display), display.Id, selected: savedIsPresent && string.Equals(display.Id, savedId, StringComparison.OrdinalIgnoreCase)));
        }

        // A saved display that is unplugged: the island is on the main one meanwhile, and the choice stays visible and kept.
        if (savedId is not null && !savedIsPresent)
            list.Add(new SettingsChoice(SettingsText.MissingDisplay, true, new RelayCommand(() => { }, () => false)));
        return list;
    }

    private SettingsChoice Monitor(string label, string? id, bool selected) =>
        new(label, selected, Save(s => s with { Island = s.Island with { PreferredMonitorId = id } }, _lifetime.Token));

    private void Changed()
    {
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(string.Empty)); // every property: the window is small
        foreach (var command in new[] { OffsetUpCommand, OffsetDownCommand, ClearFolderCommand, ConfirmResetCommand, ChooseFolderCommand, ToggleReduceMotionCommand, ToggleAutoCollapseCommand, ToggleIslandCommand, ToggleDockCommand, ToggleDockMagnifyCommand, ToggleTrayCommand, ToggleTrayUsageCommand, ToggleTrayBrowsersCommand, ToggleTraySteamCommand, ToggleActivityCardCommand, ToggleHideInFullscreenCommand, ToggleNoticesCommand, ToggleLevelNoticesCommand, ToggleNotificationsCommand, ToggleHideBannersCommand, ToggleNotificationContentCommand, ToggleMusicColorsCommand, ToggleLyricsCommand, ForgetLyricsCommand, ToggleEyesCommand, ToggleDiagnosticsCommand, ToggleUpdatesCommand, ToggleMediaPillCommand, ToggleHideInScreenshotsCommand, ToggleHideWhenDuplicatedCommand })
            ((AsyncRelayCommand)command).NotifyCanExecuteChanged();

        ((RelayCommand)AskResetCommand).NotifyCanExecuteChanged();
        ((RelayCommand)ToggleStartupCommand).NotifyCanExecuteChanged();
    }

    private void OnFault(Exception ex)
    {
        Log(DiagnosticLevel.Error, "settingswindow.fault", "Command", ErrorCode.Unexpected, ex.GetType());
        _problem = SettingsText.SaveFailed;
        _post(Changed);
    }

    private void Log(DiagnosticLevel level, string eventId, string operation, ErrorCode? code = null, Type? exception = null) =>
        _log?.Write(new DiagnosticEvent(level, eventId, Component, operation, code, ExceptionType: exception));
}
