using System.Windows.Input;
using Lunar.Desktop.Features.Notes;
using Lunar.Desktop.Navigation;

namespace Lunar.Desktop.Shell;

/// <summary>
/// A click on the collapsed island opens the page of what it shows (ADR-0032 §6): a recording opens Notes with the Records view, a countdown
/// opens Pomodoro, media opens Media. For anything else the page used last stays. With <c>island.activityCard</c> on (ADR-0036) the activity's small card
/// opens instead, and its button leads to that page. UI thread only.
/// </summary>
internal sealed class ActivityPages(IslandViewModel island, PageNavigationViewModel navigation, NotesHostViewModel notes, Func<IslandActivity, bool>? opensCard = null)
{
    /// <summary>The page of an activity, or null for the page used last.</summary>
    internal static IslandPage? PageOf(IslandActivity activity) => activity switch
    {
        IslandActivity.Recording => IslandPage.Notes,
        IslandActivity.FocusCountdown => IslandPage.Pomodoro,
        IslandActivity.MediaPlaying => IslandPage.Media,
        _ => null
    };

    /// <summary>What a click on the pill that shows <paramref name="activity"/> runs.</summary>
    public ICommand CommandFor(IslandActivity activity) => new RelayCommand(() => Open(activity));

    internal void Open(IslandActivity activity)
    {
        if (PageOf(activity) is { } page)
        {
            if (activity == IslandActivity.Recording)
                notes.IsRecordsShown = true;
            navigation.GoTo(page);
        }

        if (opensCard?.Invoke(activity) == true && island.OpenCard(activity))
            return;
        if (!island.IsExpanded && island.State != IslandVisualState.Expanding)
            island.Toggle();
    }
}
