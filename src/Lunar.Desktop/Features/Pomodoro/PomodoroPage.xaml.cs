using System.Windows.Controls;

namespace Lunar.Desktop.Features.Pomodoro;

/// <summary>The Pomodoro page (FE-36). Presentation only; everything is bound to <see cref="PomodoroPageViewModel"/>.</summary>
public partial class PomodoroPage : UserControl, Lunar.Desktop.Shell.ITravelEndSource
{
    public PomodoroPage()
    {
        InitializeComponent();
    }

    /// <summary>The time travels from the closed island while a session runs (ADR-0035 §9).</summary>
    Lunar.Desktop.Shell.TravelEnd? Lunar.Desktop.Shell.ITravelEndSource.TravelEnd =>
        DataContext is PomodoroPageViewModel { IsActive: true } ? new(Lunar.Desktop.Shell.TravelKind.FocusTime, TimeText) : null;
}
