using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace Lunar.Desktop.Features.Cards;

/// <summary>
/// The small card of one running activity (FE-51, ADR-0036). Every card binds to the view model of the activity's own page, so there is no second
/// source of truth, and has one button that leads to all pages. Presentation only.
/// </summary>
public class ActivityCard : UserControl
{
    public static readonly DependencyProperty AllPagesCommandProperty =
        DependencyProperty.Register(nameof(AllPagesCommand), typeof(ICommand), typeof(ActivityCard));

    /// <summary>Shows the whole panel, on the page of this activity.</summary>
    public ICommand? AllPagesCommand
    {
        get => (ICommand?)GetValue(AllPagesCommandProperty);
        set => SetValue(AllPagesCommandProperty, value);
    }
}
