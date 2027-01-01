using System.ComponentModel;
using Lunar.Application.Abstractions.Shell;

namespace Lunar.Desktop.Shell;

/// <summary>The keyboard side of the island window, so <see cref="IslandOpener"/> can be tested without one.</summary>
internal interface IIslandKeyboard
{
    /// <summary>The island has the keyboard.</summary>
    bool HasKeyboard { get; }

    /// <summary>Brings the keyboard to the island.</summary>
    void Take();

    /// <summary>Moves the keyboard from the window itself to the pages, so the arrow keys change pages; keeps it where it is if a control has it.</summary>
    void EnterPages();
}

/// <summary><see cref="IIslandKeyboard"/> over the real window.</summary>
internal sealed class IslandWindowKeyboard(IslandWindow window, IslandShellView shell) : IIslandKeyboard
{
    public bool HasKeyboard => window.IsActive;

    public void Take() => window.OpenForKeyboard();

    public void EnterPages()
    {
        if (window.IsKeyboardFocused)
            shell.Swiper.Focus();
    }
}

/// <summary>
/// Opens the island for the user from outside it (ADR-0032 §2): the shortcut, the tray and a second launch. It comes up with the keyboard inside,
/// also over a full-screen app, but not while the screen is duplicated. When it closes and still has the keyboard, the app the user came from
/// gets it back; after a click in another app the keyboard is already there. UI thread only.
/// </summary>
internal sealed class IslandOpener : IDisposable
{
    private readonly IslandViewModel _island;
    private readonly IslandVisibility _visibility;
    private readonly IIslandKeyboard _keyboard;
    private readonly IForegroundReturn _previous;
    private bool _tookKeyboard;
    private bool _disposed;

    public IslandOpener(IslandViewModel island, IslandVisibility visibility, IIslandKeyboard keyboard, IForegroundReturn previous)
    {
        ArgumentNullException.ThrowIfNull(island);
        ArgumentNullException.ThrowIfNull(visibility);
        ArgumentNullException.ThrowIfNull(keyboard);
        ArgumentNullException.ThrowIfNull(previous);
        _island = island;
        _visibility = visibility;
        _keyboard = keyboard;
        _previous = previous;
        _island.PropertyChanged += OnIslandChanged;
    }

    private bool IsOpen => _island.IsExpanded || _island.State == IslandVisualState.Expanding;

    /// <summary>Opens the island on the page used last, or brings the keyboard to it when it is open already.</summary>
    public void Open()
    {
        if (_disposed || !_visibility.OpenForUser())
            return;
        if (!_keyboard.HasKeyboard)
            _previous.Remember();
        _tookKeyboard = true;
        _keyboard.Take();
        if (_island.IsExpanded)
        {
            _island.ShowPages(); // it asks for Lunar, not for one activity (ADR-0036 §6)
            _keyboard.EnterPages();
        }
        else if (!IsOpen)
            _island.Toggle();
    }

    /// <summary>The shortcut: closes the island when it is open, however it was opened, and opens it otherwise.</summary>
    public void Toggle()
    {
        if (_disposed)
            return;
        if (IsOpen && !_visibility.IsHidden)
            _island.Collapse();
        else
            Open();
    }

    public void Dispose()
    {
        if (_disposed)
            return;
        _disposed = true;
        _island.PropertyChanged -= OnIslandChanged;
        _previous.Forget();
    }

    private void OnIslandChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName != nameof(IslandViewModel.State) || !_tookKeyboard)
            return;
        if (_island.State == IslandVisualState.Expanded || _island.State == IslandVisualState.Busy)
        {
            _keyboard.EnterPages();
        }
        else if (_island.State is IslandVisualState.Collapsing or IslandVisualState.Idle)
        {
            // At the first step of closing, so the next key already goes to the other app.
            _tookKeyboard = false;
            if (_keyboard.HasKeyboard)
                _previous.Return();
            else
                _previous.Forget();
        }
    }
}
