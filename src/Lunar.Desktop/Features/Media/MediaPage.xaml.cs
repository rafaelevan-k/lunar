using System.Windows.Controls;

namespace Lunar.Desktop.Features.MediaControls;

/// <summary>
/// The Media page (FE-17). Presentation only: the XAML binds to <see cref="MediaPageViewModel"/> and this class holds no media logic
/// and calls no Windows API.
/// </summary>
public partial class MediaPage : UserControl, Lunar.Desktop.Shell.ITravelEndSource
{
    public MediaPage()
    {
        InitializeComponent();
    }

    /// <summary>The picture travels from the closed island (ADR-0035 §9).</summary>
    Lunar.Desktop.Shell.TravelEnd? Lunar.Desktop.Shell.ITravelEndSource.TravelEnd =>
        DataContext is MediaPageViewModel { HasSession: true, HasArtwork: true } && ArtworkImage.Source is { } picture
            ? new(Lunar.Desktop.Shell.TravelKind.TrackPicture, ArtworkFrame, picture, ArtworkFrame.CornerRadius.TopLeft)
            : null;
}
