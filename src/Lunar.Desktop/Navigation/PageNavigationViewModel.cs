using System.ComponentModel;
using System.Windows.Input;
using Lunar.Application.Shell;
using Lunar.Desktop.Shell;

namespace Lunar.Desktop.Navigation;

/// <summary>
/// The selected page of the expanded island (FE-11): an index that always stays within the visible pages, in the user's order (ADR-0041),
/// with commands for the arrow buttons, the page dots and the keyboard. Out-of-range requests are refused (they return
/// false and change nothing). It makes no OS calls and owns no timers. Must be used on the UI thread.
/// </summary>
public sealed class PageNavigationViewModel : INotifyPropertyChanged
{
    /// <summary>How many pages Lunar has, hidden ones included.</summary>
    public static readonly int PageCount = Enum.GetValues<IslandPage>().Length;

    private readonly string[] _titles; // by page, not by place
    private PageLayout _layout = PageLayout.Parse(null, null);
    private int _selectedIndex;

    /// <param name="titles">Exactly six page titles (System, Media, Pomodoro, Converter, Notes, Usage), used for accessible names.</param>
    public PageNavigationViewModel(IReadOnlyList<string> titles)
    {
        ArgumentNullException.ThrowIfNull(titles);
        if (titles.Count != PageCount || titles.Any(string.IsNullOrWhiteSpace))
            throw new ArgumentException($"Exactly {PageCount} non-empty page titles are required.", nameof(titles));

        _titles = [.. titles];
        NextCommand = new RelayCommand(() => Next(), () => CanGoNext);
        PreviousCommand = new RelayCommand(() => Previous(), () => CanGoPrevious);
    }

    public event PropertyChangedEventHandler? PropertyChanged;

    /// <summary>The visible pages changed their order or number; raised before the selection's own changes.</summary>
    public event EventHandler? Arranged;

    /// <summary>The visible pages, in order.</summary>
    public IReadOnlyList<IslandPage> Pages => _layout.Visible;

    /// <summary>How many pages are visible.</summary>
    public int Count => _layout.Visible.Count;

    /// <summary>The titles of the visible pages, in order.</summary>
    public IReadOnlyList<string> Titles => [.. _layout.Visible.Select(page => _titles[(int)page])];

    public int SelectedIndex => _selectedIndex;

    public IslandPage SelectedPage => _layout.Visible[_selectedIndex];

    public string SelectedTitle => _titles[(int)SelectedPage];

    public bool CanGoNext => _selectedIndex < Count - 1;

    public bool CanGoPrevious => _selectedIndex > 0;

    public ICommand NextCommand { get; }

    public ICommand PreviousCommand { get; }

    /// <summary>
    /// Shows the pages in this order (ADR-0041). The selected page stays selected; when it is hidden the next visible one takes its place, or the
    /// one before it. False when nothing changed.
    /// </summary>
    public bool Arrange(PageLayout layout)
    {
        ArgumentNullException.ThrowIfNull(layout);
        if (layout.Visible.SequenceEqual(_layout.Visible))
        {
            _layout = layout;
            return false;
        }

        var selected = SelectedPage;
        var all = layout.All.ToList();
        var from = all.IndexOf(selected);
        var page = all.Skip(from).Concat(all.Take(from).Reverse()).First(layout.IsVisible);
        _layout = layout;
        _selectedIndex = layout.Visible.ToList().IndexOf(page);
        Arranged?.Invoke(this, EventArgs.Empty);
        RaiseSelection();
        return true;
    }

    /// <summary>Selects a page by name. False (and no change) when it is hidden or already selected.</summary>
    public bool GoTo(IslandPage page) => GoTo(_layout.Visible.ToList().IndexOf(page));

    /// <summary>
    /// Selects a page by its place, for the dots, the tabs and swiping; other code asks by name. False (and no change) when the index is out of
    /// range or already selected.
    /// </summary>
    public bool GoTo(int index)
    {
        if (index < 0 || index >= Count || index == _selectedIndex)
            return false;

        _selectedIndex = index;
        RaiseSelection();
        return true;
    }

    private void RaiseSelection()
    {
        Raise(nameof(SelectedIndex));
        Raise(nameof(SelectedTitle));
        Raise(nameof(CanGoNext));
        Raise(nameof(CanGoPrevious));
        ((RelayCommand)NextCommand).NotifyCanExecuteChanged();
        ((RelayCommand)PreviousCommand).NotifyCanExecuteChanged();
    }

    public bool Next() => GoTo(_selectedIndex + 1);

    public bool Previous() => GoTo(_selectedIndex - 1);

    private void Raise(string name) => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
}
