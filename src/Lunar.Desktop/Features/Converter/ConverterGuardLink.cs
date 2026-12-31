using System.ComponentModel;
using Lunar.Application.Shell;
using Lunar.Application.Shell.Models;

namespace Lunar.Desktop.Features.Converter;

/// <summary>
/// Keeps the island open while the file dialog is up or files are being dragged over the Converter page (PRD section 3: no
/// auto-collapse while a dialog is open or a drag/drop is active). It only passes the page's flags to its own
/// source in the island's guards, so it never clears what another part of the island reports (ADR-0030).
/// Use on the UI thread; dispose to let go (the guards are cleared).
/// </summary>
internal sealed class ConverterGuardLink : IDisposable
{
    private readonly IslandGuardSet.Source _guards;
    private readonly ConverterPageViewModel _page;
    private bool _disposed;

    public ConverterGuardLink(IslandGuardSet guards, ConverterPageViewModel page)
    {
        ArgumentNullException.ThrowIfNull(guards);
        ArgumentNullException.ThrowIfNull(page);
        _guards = guards.AddSource();
        _page = page;
        page.PropertyChanged += OnPageChanged;
    }

    public void Dispose()
    {
        if (_disposed)
            return;
        _disposed = true;
        _page.PropertyChanged -= OnPageChanged;
        _guards.Dispose();
    }

    private void OnPageChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (!_disposed && e.PropertyName is nameof(ConverterPageViewModel.IsDialogOpen) or nameof(ConverterPageViewModel.IsDragActive) or nameof(ConverterPageViewModel.IsConfirmingOverwrite))
        {
            _guards.Set(new IslandGuards
            {
                DialogOpen = _page.IsDialogOpen,
                DragActive = _page.IsDragActive,
                ConfirmationPending = _page.IsConfirmingOverwrite
            });
        }
    }
}
