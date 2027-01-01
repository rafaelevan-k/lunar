using Lunar.Desktop.Features.Pomodoro;
using Lunar.Desktop.Shell;

namespace Lunar.Desktop.Features.Cards;

/// <summary>The card for a focus session, over the Pomodoro page's view model.</summary>
public partial class FocusCard : ActivityCard, ITravelEndSource
{
    public FocusCard()
    {
        InitializeComponent();
    }

    TravelEnd? ITravelEndSource.TravelEnd => DataContext is PomodoroPageViewModel { IsActive: true } ? new(TravelKind.FocusTime, TimeText) : null;
}
