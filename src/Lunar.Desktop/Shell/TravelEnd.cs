using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace Lunar.Desktop.Shell;

/// <summary>What can travel between the closed island and its page (ADR-0035 §9).</summary>
internal enum TravelKind
{
    TrackPicture,
    FocusTime
}

/// <summary>One end of a journey: the element that stays hidden while its copy travels, and what the copy is drawn from.</summary>
/// <param name="Picture">The picture, cut to <paramref name="Radius"/>; null for text.</param>
internal sealed record TravelEnd(TravelKind Kind, FrameworkElement Element, ImageSource? Picture = null, double Radius = 0)
{
    internal TextBlock? Text => Element as TextBlock;
}

/// <summary>A view that shows something that can travel. Presentation only.</summary>
internal interface ITravelEndSource
{
    /// <summary>What can travel from or to this view now, or null while it does not show it.</summary>
    TravelEnd? TravelEnd { get; }
}
