using System.ComponentModel;
using Lunar.Desktop.Features.MediaControls;
using Lunar.Desktop.Features.Pomodoro;
using Lunar.Desktop.Features.Recorder;

namespace Lunar.Desktop.Shell;

/// <summary>
/// Closes the small card when its activity ends while it is open (ADR-0036 §5): the recording or the focus session stopped, or the last player went
/// away. A paused player keeps its card, so it can be played again. A notification's card is not one of these (ADR-0045). UI thread only.
/// </summary>
internal sealed class ActivityCards : IDisposable
{
    private readonly IslandViewModel _island;
    private readonly RecordsViewModel _records;
    private readonly PomodoroPageViewModel _focus;
    private readonly MediaPageViewModel _media;
    private bool _disposed;

    public ActivityCards(IslandViewModel island, RecordsViewModel records, PomodoroPageViewModel focus, MediaPageViewModel media)
    {
        ArgumentNullException.ThrowIfNull(island);
        ArgumentNullException.ThrowIfNull(records);
        ArgumentNullException.ThrowIfNull(focus);
        ArgumentNullException.ThrowIfNull(media);
        _island = island;
        _records = records;
        _focus = focus;
        _media = media;
        records.PropertyChanged += OnActivityChanged;
        focus.PropertyChanged += OnActivityChanged;
        media.PropertyChanged += OnActivityChanged;
    }

    /// <summary>The activity has a card and something to show in it.</summary>
    public bool CanShow(IslandActivity activity) => activity switch
    {
        IslandActivity.Recording => _records.ShowsInIsland,
        IslandActivity.FocusCountdown => _focus.IsActive,
        IslandActivity.MediaPlaying => _media.HasSession,
        _ => false
    };

    public void Dispose()
    {
        if (_disposed)
            return;
        _disposed = true;
        _records.PropertyChanged -= OnActivityChanged;
        _focus.PropertyChanged -= OnActivityChanged;
        _media.PropertyChanged -= OnActivityChanged;
    }

    private void OnActivityChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (!_disposed && e.PropertyName is nameof(RecordsViewModel.ShowsInIsland) or nameof(PomodoroPageViewModel.IsActive) or nameof(MediaPageViewModel.HasSession) &&
            _island.Card is { } card and not IslandActivity.Notification && !CanShow(card))
            _island.Collapse();
    }
}
