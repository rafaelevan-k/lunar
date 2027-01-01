using Lunar.Application.Abstractions.Diagnostics;
using Lunar.Application.Abstractions.Settings;
using Lunar.Application.Abstractions.Shell;
using Lunar.Application.Settings;
using Lunar.Desktop.Features.Settings;
using Lunar.Desktop.Shell;
using Lunar.Domain.Shared;

namespace Lunar.Desktop.Features.Introduction;

/// <summary>
/// Opens the introduction (ADR-0039), never more than one: by itself on the very first start, and from Settings at any time. Use on the UI thread.
/// </summary>
internal sealed class IntroductionLauncher : IDisposable
{
    private readonly SettingsService _settings;
    private readonly Func<SettingsViewModel> _choices;
    private readonly Func<string?> _shortcut;
    private readonly CaptureExclusionGuard? _capture;
    private readonly IDiagnosticLog? _log;
    private readonly bool _interactive;
    private readonly IWindowFrame? _frame;
    private IntroductionWindow? _window;
    private IntroductionViewModel? _model;
    private bool _disposed;

    /// <param name="choices">A new view model of the settings for each time the window opens.</param>
    /// <param name="shortcut">The keys that open the island, or null while they do not work.</param>
    internal IntroductionLauncher(
        SettingsService settings, Func<SettingsViewModel> choices, Func<string?> shortcut, CaptureExclusionGuard? capture = null, IDiagnosticLog? log = null, bool interactive = true,
        IWindowFrame? frame = null)
    {
        _frame = frame;
        _settings = settings;
        _choices = choices;
        _shortcut = shortcut;
        _capture = capture;
        _log = log;
        _interactive = interactive;
    }

    internal IntroductionWindow? Window => _window;

    /// <summary>
    /// True only when Lunar has never had settings on this PC. An update, a repaired file, a file of a newer Lunar and a file that could not be read
    /// are all somebody who has used Lunar before.
    /// </summary>
    internal static bool IsFirstStart(Result<SettingsLoadResult> loaded) =>
        loaded.IsSuccess && loaded.Value is { Recovery: SettingsRecovery.CreatedDefaults, Settings.Island.IntroductionSeen: false };

    internal void Show()
    {
        if (_disposed)
            return;
        if (_window is { } open)
        {
            if (open.WindowState == System.Windows.WindowState.Minimized)
                open.WindowState = System.Windows.WindowState.Normal;
            if (_interactive)
                open.Activate();
            return;
        }

        _model = new IntroductionViewModel(_choices(), _shortcut);
        _window = new IntroductionWindow(_model) { Frame = _frame };
        _capture?.Attach(_window); // hidden from screen sharing before it is shown (ADR-0019)
        _window.Closed += OnClosed;
        if (!_interactive)
        {
            // Tests only: far off screen, not in the taskbar, never taking focus from whatever the user is doing.
            _window.WindowStartupLocation = System.Windows.WindowStartupLocation.Manual;
            _window.Left = -20000;
            _window.Top = -20000;
            _window.ShowActivated = false;
            _window.ShowInTaskbar = false;
        }

        _window.Show();
        if (_interactive)
            _window.Activate();
        _ = MarkSeenAsync();
    }

    public void Dispose()
    {
        if (_disposed)
            return;
        _disposed = true;
        _window?.Close();
    }

    // Written as soon as it is on screen, so however it ends (closed, a sign-out, a crash) it never comes back by itself.
    private async Task MarkSeenAsync()
    {
        if (_settings.Current.Island.IntroductionSeen || _settings.IsReadOnly)
            return;
        var saved = await _settings.UpdateAsync(s => s with { Island = s.Island with { IntroductionSeen = true } }, CancellationToken.None).ConfigureAwait(false);
        if (saved.IsFailure)
            _log?.Write(new DiagnosticEvent(DiagnosticLevel.Warning, "introduction.seen.save.failed", "Introduction", "Show", saved.Error!.Code));
    }

    private void OnClosed(object? sender, EventArgs e)
    {
        if (sender is IntroductionWindow window)
            window.Closed -= OnClosed;
        _model?.Dispose();
        _model = null;
        _window = null;
    }
}
