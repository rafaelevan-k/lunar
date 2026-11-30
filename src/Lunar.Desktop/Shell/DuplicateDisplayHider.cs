using Lunar.Application.Abstractions.Diagnostics;
using Lunar.Application.Abstractions.Shell;
using Lunar.Application.Settings;

namespace Lunar.Desktop.Shell;

/// <summary>What <see cref="DuplicateDisplayHider"/> does to the island; the real one is the island window.</summary>
internal interface IIslandVisibility
{
    /// <summary>True while the island is open (the panel, not the pill).</summary>
    bool IsOpen { get; }

    /// <summary>Closes the panel back to the pill, so the island never comes back open over the user's work.</summary>
    void Collapse();

    /// <summary>The window is not shown at all: nothing to see, click or focus.</summary>
    void Hide();

    /// <summary>The window is shown again where it was placed, without taking focus.</summary>
    void Show();
}

/// <summary>The island window and its state machine as <see cref="IIslandVisibility"/>.</summary>
internal sealed class IslandWindowVisibility(IslandWindow window, IslandViewModel viewModel) : IIslandVisibility
{
    public bool IsOpen => viewModel.IsExpandedLayout;

    public void Collapse()
    {
        if (viewModel.CollapseCommand.CanExecute(null))
            viewModel.CollapseCommand.Execute(null);
    }

    public void Hide() => window.Hide();

    public void Show() => window.Show(); // ShowActivated is false: the island never takes focus by appearing
}

/// <summary>
/// Hides the island while Windows duplicates the screen and the setting <c>privacy.hideWhenDuplicated</c> is on (ADR-0029, FE-42). Capture
/// exclusion (ADR-0019) cannot keep Lunar off a projector on a cable, and in Duplicate mode every output shows the same picture, so the island
/// leaves every display, the user's own included, and comes back collapsed when duplication ends or the setting is turned off.
/// <list type="bullet">
/// <item>The layout is asked once at <see cref="Start"/>, again on every <see cref="IWindowEnvironment.DisplaysChanged"/> (already debounced)
/// and on every settings change.</item>
/// <item>A layout that cannot be read never hides the island: Lunar does not guess.</item>
/// <item>Recording, focus, media and usage keep running; only the window is hidden. Windows the user opens on purpose (Settings, the tray
/// menu, the translation overlay) are not touched.</item>
/// </list>
/// UI thread only, except the display event, which is marshalled through <c>post</c>.
/// </summary>
internal sealed class DuplicateDisplayHider : IDisposable
{
    private const string Component = "DuplicateHider";

    private readonly IDisplayDuplication _duplication;
    private readonly IWindowEnvironment _environment;
    private readonly SettingsService _settings;
    private readonly IIslandVisibility _island;
    private readonly Action<Action> _post;
    private readonly IDiagnosticLog? _log;
    private bool _started;
    private bool _disposed;

    public DuplicateDisplayHider(IDisplayDuplication duplication, IWindowEnvironment environment, SettingsService settings,
        IIslandVisibility island, Action<Action> post, IDiagnosticLog? log = null)
    {
        ArgumentNullException.ThrowIfNull(duplication);
        ArgumentNullException.ThrowIfNull(environment);
        ArgumentNullException.ThrowIfNull(settings);
        ArgumentNullException.ThrowIfNull(island);
        ArgumentNullException.ThrowIfNull(post);
        _duplication = duplication;
        _environment = environment;
        _settings = settings;
        _island = island;
        _post = post;
        _log = log;
    }

    /// <summary>True while the island is hidden because the screen is duplicated.</summary>
    public bool IsHidden { get; private set; }

    /// <summary>Raised on the UI thread when <see cref="IsHidden"/> changes.</summary>
    public event Action? Changed;

    /// <summary>
    /// Decides once, before the island is first shown, and starts following display and settings changes. When this leaves
    /// <see cref="IsHidden"/> true the caller must not show the island. Call once.
    /// </summary>
    public void Start()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (_started)
            return;
        _started = true;
        _environment.DisplaysChanged += OnDisplaysChanged;
        _settings.Changed += OnSettingsChanged;
        IsHidden = ShouldHide();
        if (IsHidden)
            Log("display.duplicate.on");
    }

    /// <summary>Asks again and hides or shows the island. Safe to call repeatedly; UI thread only.</summary>
    internal void Evaluate()
    {
        if (_disposed || !_started)
            return;

        var hide = ShouldHide();
        if (hide == IsHidden)
            return;

        IsHidden = hide;
        if (hide)
        {
            if (_island.IsOpen)
                _island.Collapse();
            _island.Hide();
            Log("display.duplicate.on");
        }
        else
        {
            _island.Show();
            Log("display.duplicate.off");
        }

        Changed?.Invoke();
    }

    public void Dispose()
    {
        if (_disposed)
            return;
        _disposed = true;
        _environment.DisplaysChanged -= OnDisplaysChanged;
        _settings.Changed -= OnSettingsChanged;
        Changed = null;
    }

    private bool ShouldHide()
    {
        if (!_settings.Current.Privacy.HideWhenDuplicated)
            return false;
        var duplicating = _duplication.IsDuplicating();
        return duplicating.IsSuccess && duplicating.Value; // the adapter has logged a failure; an unknown layout never hides
    }

    // Raised on a thread-pool thread (ADR-0010).
    private void OnDisplaysChanged()
    {
        if (!_disposed)
            _post(Evaluate);
    }

    private void OnSettingsChanged(object? sender, SettingsChangedEventArgs e)
    {
        if (!_disposed && e.Previous.Privacy.HideWhenDuplicated != e.Current.Privacy.HideWhenDuplicated)
            _post(Evaluate);
    }

    private void Log(string eventId) =>
        _log?.Write(new DiagnosticEvent(DiagnosticLevel.Information, eventId, Component, "Evaluate"));
}
