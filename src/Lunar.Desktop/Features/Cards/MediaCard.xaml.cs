using Lunar.Desktop.Features.MediaControls;
using Lunar.Desktop.Shell;

namespace Lunar.Desktop.Features.Cards;

/// <summary>The card for music or video, over the Media page's view model.</summary>
public partial class MediaCard : ActivityCard, ITravelEndSource
{
    public MediaCard()
    {
        InitializeComponent();
    }

    TravelEnd? ITravelEndSource.TravelEnd =>
        DataContext is MediaPageViewModel { HasSession: true, HasArtwork: true } && ArtworkImage.Source is { } picture
            ? new(TravelKind.TrackPicture, ArtworkFrame, picture, ArtworkFrame.CornerRadius.TopLeft)
            : null;
}
