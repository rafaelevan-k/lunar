using System.Windows;
using Lunar.Desktop.Features.Converter;
using Lunar.Desktop.Navigation;
using Lunar.Desktop.Resources;

namespace Lunar.Desktop.Shell;

/// <summary>
/// Files dropped on the closed island land in the Converter (ADR-0042). While they hover the pill says so; the drop opens the Converter page with the
/// files in its list, and nothing converts by itself. Refused while the island is not closed, the page is hidden or its dialog is open. The names go to
/// the page and nowhere else. UI thread only.
/// </summary>
internal sealed class PillDrop : IDisposable
{
    // The drag leaves one element of the pill and enters the next when the pill changes what it shows, and WPF reports both. Only a drag that does
    // not come back has left.
    internal static readonly TimeSpan LeaveDelay = TimeSpan.FromMilliseconds(120);

    private readonly UIElement _target;
    private readonly IslandViewModel _island;
    private readonly IslandActivityController _activity;
    private readonly PageNavigationViewModel _navigation;
    private readonly ConverterPageViewModel _converter;
    private readonly IOneShotTimer _leave;
    private readonly NoticePillView _view = new();

    public PillDrop(UIElement target, IslandViewModel island, IslandActivityController activity, PageNavigationViewModel navigation, ConverterPageViewModel converter, IOneShotTimer leave)
    {
        ArgumentNullException.ThrowIfNull(target);
        ArgumentNullException.ThrowIfNull(island);
        ArgumentNullException.ThrowIfNull(activity);
        ArgumentNullException.ThrowIfNull(navigation);
        ArgumentNullException.ThrowIfNull(converter);
        ArgumentNullException.ThrowIfNull(leave);
        _target = target;
        _island = island;
        _activity = activity;
        _navigation = navigation;
        _converter = converter;
        _leave = leave;
        _view.Show(new PillMessage("\uE8AB", Strings.Get("Island.DropToConvert")));
        target.AllowDrop = true;
        target.DragEnter += OnDrag;
        target.DragOver += OnDrag;
        target.DragLeave += OnDragLeave;
        target.Drop += OnDrop;
    }

    private bool CanTake => _island.State == IslandVisualState.Idle && _navigation.Pages.Contains(IslandPage.Converter) && !_converter.IsDialogOpen;

    public void Dispose()
    {
        _target.AllowDrop = false;
        _target.DragEnter -= OnDrag;
        _target.DragOver -= OnDrag;
        _target.DragLeave -= OnDragLeave;
        _target.Drop -= OnDrop;
        _leave.Dispose();
        _activity.SetBanner(IslandBanner.Drop, null);
    }

    // The open Converter page has already handled its own drags; anything else that reaches the pill is refused.
    private void OnDrag(object sender, DragEventArgs e)
    {
        var takes = e.Data.GetDataPresent(DataFormats.FileDrop) && CanTake;
        e.Effects = takes ? DragDropEffects.Copy : DragDropEffects.None;
        e.Handled = true;
        _leave.Cancel();
        _activity.SetBanner(IslandBanner.Drop, takes ? _view : null);
    }

    private void OnDragLeave(object sender, DragEventArgs e) => _leave.Schedule(LeaveDelay, () => _activity.SetBanner(IslandBanner.Drop, null));

    private void OnDrop(object sender, DragEventArgs e)
    {
        _leave.Cancel();
        _activity.SetBanner(IslandBanner.Drop, null);
        e.Handled = true;
        if (!CanTake || e.Data.GetData(DataFormats.FileDrop) is not string[] names)
        {
            e.Effects = DragDropEffects.None;
            return;
        }

        e.Effects = DragDropEffects.Copy; // never a move: the originals stay
        _converter.ConvertMoreCommand.Execute(null); // the step with the list, also when earlier conversions are on screen
        _converter.AddFiles(names);
        _navigation.GoTo(IslandPage.Converter);
        _island.Toggle();
    }
}
