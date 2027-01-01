using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;

namespace Lunar.Desktop.Features.MediaControls;

/// <summary>
/// The Media page (FE-17). Presentation only: the XAML binds to <see cref="MediaPageViewModel"/> and this class holds no media logic
/// and calls no Windows API. It only moves the keyboard between the two buttons that open and close the lyrics (FE-62), because each is
/// gone once it was pressed.
/// </summary>
public partial class MediaPage : UserControl, Lunar.Desktop.Shell.ITravelEndSource
{
    public MediaPage()
    {
        InitializeComponent();
    }

    /// <summary>The picture travels from the closed island (ADR-0035 §9); there is none while the lyrics take its place.</summary>
    Lunar.Desktop.Shell.TravelEnd? Lunar.Desktop.Shell.ITravelEndSource.TravelEnd =>
        DataContext is MediaPageViewModel { ShowsSession: true, HasArtwork: true } && ArtworkImage.Source is { } picture
            ? new(Lunar.Desktop.Shell.TravelKind.TrackPicture, ArtworkFrame, picture, ArtworkFrame.CornerRadius.TopLeft)
            : null;

    private void OnLyricsButtonClick(object sender, RoutedEventArgs e)
    {
        if (LyricsButton.IsKeyboardFocused)
            Dispatcher.BeginInvoke(DispatcherPriority.Input, new Action(LyricsPanel.FocusCloseButton));
    }

    private void OnLyricsClosed(object? sender, EventArgs e) =>
        Dispatcher.BeginInvoke(DispatcherPriority.Input, new Action(() => LyricsButton.Focus()));
}
