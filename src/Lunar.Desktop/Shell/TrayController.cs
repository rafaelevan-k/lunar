using System.Drawing;
using Lunar.Desktop.Resources;
using Forms = System.Windows.Forms;

namespace Lunar.Desktop.Shell;

/// <summary>
/// Notification-area icon and its context menu. Owns exactly one icon, removes it when disposed, and only
/// raises the callbacks it is given: it holds no application logic. "Settings" opens the Settings window (FE-23). "Start with Windows" shows
/// and flips the shared <see cref="Features.Settings.StartupSwitch"/> (read again each time the menu opens); without one it is disabled.
/// </summary>
internal sealed class TrayController : IDisposable
{
    private const string IconResource = "Lunar.Desktop.Resources.Lunar.ico";

    private readonly Action _open;
    private readonly Action _exit;
    private readonly Action? _openSettings;
    private readonly Features.Settings.StartupSwitch? _startup;
    private readonly Icon _iconImage;
    private readonly Forms.ContextMenuStrip _menu;
    private readonly Forms.NotifyIcon _icon;
    private bool _duplicated;
    private bool _fullscreen;
    private bool _off;

    /// <param name="visible">False only in tests, so no icon appears in the user's notification area.</param>
    /// <param name="openSettings">Opens the Settings window; when null the item stays disabled and says so.</param>
    /// <param name="startup">The shared Start with Windows switch; when null the item stays disabled and says so.</param>
    internal TrayController(Action open, Action exit, bool visible = true, Action? openSettings = null,
        Features.Settings.StartupSwitch? startup = null, Action? translate = null)
    {
        _open = open;
        _exit = exit;
        _openSettings = openSettings;
        _startup = startup;

        using var stream = typeof(TrayController).Assembly.GetManifestResourceStream(IconResource)
            ?? throw new InvalidOperationException("The tray icon resource is missing.");
        _iconImage = new Icon(stream);

        OpenItem = new Forms.ToolStripMenuItem(Strings.Get("Tray.Open"));
        SettingsItem = new Forms.ToolStripMenuItem(Strings.Get("Tray.Settings"))
        {
            Enabled = openSettings is not null,
            ToolTipText = Strings.Get(openSettings is null ? "Tray.SettingsMissingTip" : "Tray.SettingsTip")
        };
        StartupItem = new Forms.ToolStripMenuItem(Strings.Get("Tray.Startup"));
        ShowStartup();
        ExitItem = new Forms.ToolStripMenuItem(Strings.Get("Tray.Exit"));

        OpenItem.Click += OnOpen;
        SettingsItem.Click += OnSettings;
        StartupItem.Click += OnStartup;
        ExitItem.Click += OnExit;

        _menu = new Forms.ContextMenuStrip { ShowItemToolTips = true };
        _menu.Opening += OnMenuOpening;
        _menu.Items.AddRange([OpenItem, SettingsItem, StartupItem, new Forms.ToolStripSeparator(), ExitItem]);
        if (translate is not null)
        {
            // ADR-0028 §1: the tray is one of the three ways to ask for a screen translation.
            TranslateItem = new Forms.ToolStripMenuItem(Strings.Get("Tray.Translate"));
            TranslateItem.Click += (_, _) => translate();
            _menu.Items.Insert(1, TranslateItem);
        }

        _icon = new Forms.NotifyIcon { Icon = _iconImage, Text = "Lunar", ContextMenuStrip = _menu };
        _icon.MouseClick += OnIconClick;
        _icon.Visible = visible;
    }

    internal bool IsDisposed { get; private set; }

    internal Forms.ToolStripMenuItem OpenItem { get; }

    /// <summary>"Translate screen" (ADR-0028), when translation is wired in.</summary>
    internal Forms.ToolStripMenuItem? TranslateItem { get; }

    internal Forms.ToolStripMenuItem SettingsItem { get; }

    internal Forms.ToolStripMenuItem StartupItem { get; }

    internal Forms.ToolStripMenuItem ExitItem { get; }

    internal Forms.ContextMenuStrip Menu => _menu;

    /// <summary>The icon's hover text: "Lunar", or why the island is not on screen (ADR-0029).</summary>
    internal string IconText => _icon.Text;

    /// <summary>
    /// The island is hidden because the screen is duplicated (ADR-0029): the icon's hover text says so, and Open says it cannot show the island
    /// until duplication ends or the setting is off.
    /// </summary>
    internal void SetHiddenForDuplicate(bool hidden)
    {
        _duplicated = hidden;
        ShowHidden();
    }

    /// <summary>The island is hidden because an app is full screen (ADR-0031): the hover text says so. Open still brings it up.</summary>
    internal void SetHiddenForFullscreen(bool hidden)
    {
        _fullscreen = hidden;
        ShowHidden();
    }

    /// <summary>The island is switched off (FE-79): there is nothing to open, so a click on the icon opens Settings and the menu leaves Open out.</summary>
    internal void SetIslandOff(bool off)
    {
        _off = off;
        ShowHidden();
    }

    private void ShowHidden()
    {
        if (IsDisposed)
            return;
        OpenItem.Available = !_off;
        var text = _off ? Strings.Get("Tray.IslandOff") : _duplicated ? Strings.Get("Tray.HiddenWhileDuplicated") : _fullscreen ? Strings.Get("Tray.HiddenInFullscreen") : "Lunar";
        _icon.Text = text.Length <= 127 ? text : text[..127]; // Windows' limit for the hover text
        OpenItem.ToolTipText = _duplicated ? Strings.Get("Tray.OpenHiddenTip") : null;
    }

    public void Dispose()
    {
        if (IsDisposed)
            return;
        IsDisposed = true;

        // Hide first so the icon leaves the notification area immediately instead of lingering.
        _icon.Visible = false;
        _icon.MouseClick -= OnIconClick;
        OpenItem.Click -= OnOpen;
        SettingsItem.Click -= OnSettings;
        StartupItem.Click -= OnStartup;
        ExitItem.Click -= OnExit;
        _menu.Opening -= OnMenuOpening;
        _icon.Dispose();
        _menu.Dispose();
        _iconImage.Dispose();
    }

    private void OnIconClick(object? sender, Forms.MouseEventArgs e)
    {
        if (e.Button == Forms.MouseButtons.Left)
            _open();
    }

    private void OnOpen(object? sender, EventArgs e) => _open();

    private void OnSettings(object? sender, EventArgs e) => _openSettings?.Invoke();

    private void OnExit(object? sender, EventArgs e) => _exit();

    // Windows may have changed it meanwhile (Task Manager, or the Settings window): read it again before the menu shows.
    private void OnMenuOpening(object? sender, System.ComponentModel.CancelEventArgs e)
    {
        _startup?.Refresh();
        ShowStartup();
    }

    private void OnStartup(object? sender, EventArgs e)
    {
        if (_startup is null)
            return;
        var result = _startup.Toggle();
        ShowStartup(failed: result.IsFailure);
    }

    private void ShowStartup(bool failed = false)
    {
        var available = _startup?.IsAvailable == true;
        StartupItem.Enabled = available;
        StartupItem.Checked = available && _startup!.IsOn;
        StartupItem.ToolTipText = Strings.Get(failed ? "Tray.StartupFailedTip" : available ? "Tray.StartupTip" : "Tray.StartupUnavailableTip");
    }
}
