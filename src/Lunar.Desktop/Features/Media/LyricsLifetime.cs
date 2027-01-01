using System.ComponentModel;
using Lunar.Desktop.Navigation;
using Lunar.Desktop.Shell;

namespace Lunar.Desktop.Features.MediaControls;

/// <summary>
/// Tells the lyrics whether they are on screen (FE-62): the island is open (or on its way), shows its pages and not a small card, and the Media page is the
/// one on show. The other pages stay in the visual tree beside it, so the panel cannot see this by itself.
/// </summary>
internal sealed class LyricsLifetime : IDisposable
{
    private readonly IslandViewModel _island;
    private readonly PageNavigationViewModel _navigation;
    private readonly LyricsViewModel _lyrics;
    private bool _disposed;

    public LyricsLifetime(IslandViewModel island, PageNavigationViewModel navigation, LyricsViewModel lyrics)
    {
        ArgumentNullException.ThrowIfNull(island);
        ArgumentNullException.ThrowIfNull(navigation);
        ArgumentNullException.ThrowIfNull(lyrics);
        _island = island;
        _navigation = navigation;
        _lyrics = lyrics;
        island.PropertyChanged += OnIslandChanged;
        navigation.PropertyChanged += OnNavigationChanged;
        Apply();
    }

    public void Dispose()
    {
        if (_disposed)
            return;
        _disposed = true;
        _island.PropertyChanged -= OnIslandChanged;
        _navigation.PropertyChanged -= OnNavigationChanged;
        _lyrics.SetOnScreen(false);
    }

    private void OnIslandChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(IslandViewModel.IsExpandedLayout) or nameof(IslandViewModel.IsCardLayout))
            Apply();
    }

    private void OnNavigationChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(PageNavigationViewModel.SelectedIndex))
            Apply();
    }

    private void Apply() =>
        _lyrics.SetOnScreen(_island is { IsExpandedLayout: true, IsCardLayout: false } && _navigation.SelectedPage == IslandPage.Media);
}
