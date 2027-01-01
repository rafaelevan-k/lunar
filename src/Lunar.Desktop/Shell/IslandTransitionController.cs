using System.ComponentModel;
using System.Windows.Threading;

namespace Lunar.Desktop.Shell;

/// <summary>
/// Moves the island between pill and panel (FE-10, ADR-0035) for the transitions the view model starts, and reports each arrival back with its
/// transition id. The state machine (BE-09) decides what happens; this class only moves the outline:
/// - Expanding: the window is already at the expanded height (IslandPositionController; its width never changes, FE-33) and the outline grows on a
///   spring. The island is reported open when the outline first reaches the panel, so it can be used during the last small swing.
/// - Collapsing: the outline shrinks to the idle size, and the window loses its height only when it rests.
/// - Interruption: a reversal keeps the outline's live size and speed, so there is no jump, and the replaced movement is never reported; a late or
///   repeated completion is also ignored by the state machine.
/// - Reduced motion: no movement. The pill is placed at once and the transition is completed on the next dispatcher
///   turn (never from inside the property-change notification that started it).
/// It owns no timer; a movement is drawn once per frame of WPF and nothing runs at rest. Must be used on the UI thread.
/// </summary>
public sealed class IslandTransitionController : IDisposable
{
    private readonly IslandWindow _window;
    private readonly IslandViewModel _viewModel;
    private bool _reduceMotion;
    private bool _disposed;

    public IslandTransitionController(IslandWindow window, IslandViewModel viewModel, bool reduceMotion)
    {
        ArgumentNullException.ThrowIfNull(window);
        ArgumentNullException.ThrowIfNull(viewModel);
        _window = window;
        _viewModel = viewModel;
        _reduceMotion = reduceMotion;
        _viewModel.PropertyChanged += OnViewModelChanged;
    }

    /// <summary>The motion setting changed (ADR-0016); the next transition follows it. UI thread only.</summary>
    internal void SetReduceMotion(bool reduceMotion) => _reduceMotion = reduceMotion;

    public void Dispose()
    {
        if (_disposed)
            return;
        _disposed = true;
        _viewModel.PropertyChanged -= OnViewModelChanged;
        _window.ResetPill(!_viewModel.IsExpandedLayout, _viewModel.IdleWidth, _viewModel.IdleHeight);
    }

    private void OnViewModelChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (_disposed)
            return;

        if (e.PropertyName is nameof(IslandViewModel.IdleWidth) or nameof(IslandViewModel.IdleHeight))
        {
            ResizeIdlePill();
            return;
        }

        if (e.PropertyName == nameof(IslandViewModel.PagesShown))
        {
            GrowIntoPanel();
            return;
        }

        // The view model raises State first, then IsExpandedLayout (the position controller resizes the window), then TransitionId.
        if (e.PropertyName != nameof(IslandViewModel.TransitionId))
            return;

        var id = _viewModel.TransitionId;
        switch (_viewModel.State)
        {
            case IslandVisualState.Expanding:
                Run(IdleSize, _window.OpenSize, IslandMotion.Open, () => _viewModel.CompleteExpansion(id), id);
                break;
            case IslandVisualState.Collapsing:
                Run(_window.OpenSize, IdleSize, IslandMotion.Close, () => _viewModel.CompleteCollapse(id), id);
                break;
            default:
                // A completion (or exit) has finished the transition. An open island may still be on its last small swing; it rests by itself.
                if (!(_viewModel.IsExpandedLayout && _window.IsMoving))
                    Rest();
                break;
        }
    }

    // What the collapsed island shows changed: only the pill changes width, inside a window that stays where it is. While expanded it waits for the collapse.
    private void ResizeIdlePill()
    {
        if (_viewModel.State != IslandVisualState.Idle)
            return;
        var width = _viewModel.IdleWidth;
        if (_reduceMotion)
        {
            _window.ResetPill(idle: true, width, _viewModel.IdleHeight);
            return;
        }

        var target = IdleSize;
        var now = _window.OutlineSize;
        var stage = new System.Windows.Size(Math.Max(now.Width, target.Width), target.Height);
        _window.MovePill(now, target, stage, target, IslandMotion.Resize, () => { }, Rest);
    }

    // ADR-0036: the card becomes the panel. The island stays open, so no state changes; the window already has the panel's size.
    private void GrowIntoPanel()
    {
        if (_reduceMotion)
        {
            Rest();
            return;
        }

        _window.MovePill(_window.OutlineSize, _window.PanelSize, _window.PanelSize, IdleSize, IslandMotion.Open, () => { }, Rest);
    }

    private System.Windows.Size IdleSize => new(_viewModel.IdleWidth, _viewModel.IdleHeight);

    private void Rest()
    {
        if (!_disposed)
            _window.ResetPill(!_viewModel.IsExpandedLayout, _viewModel.IdleWidth, _viewModel.IdleHeight);
    }

    private void Run(System.Windows.Size rest, System.Windows.Size to, IslandMotion motion, Action complete, long id)
    {
        if (_reduceMotion)
        {
            _window.PlaceOutline(to);
            _window.Dispatcher.BeginInvoke(DispatcherPriority.Send, () =>
            {
                if (!_disposed && _viewModel.TransitionId == id)
                    complete();
            });
            return;
        }

        // Open, the island can be used as soon as it looks finished; closed, the window may lose its height only when nothing moves any more.
        var opening = motion == IslandMotion.Open;
        _window.MovePill(rest, to, _window.OpenSize, IdleSize, motion,
            opening ? complete : () => { },
            opening ? Rest : complete);
    }
}
