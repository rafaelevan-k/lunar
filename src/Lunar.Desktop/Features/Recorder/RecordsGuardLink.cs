using System.ComponentModel;
using Lunar.Application.Shell;
using Lunar.Application.Shell.Models;

namespace Lunar.Desktop.Features.Recorder;

/// <summary>
/// Keeps the island open while the Records folder dialog is up (ADR-0030, FE-43). Use on the UI thread; dispose to let go.
/// </summary>
internal sealed class RecordsGuardLink : IDisposable
{
    private readonly IslandGuardSet.Source _guards;
    private readonly RecordsViewModel _records;

    public RecordsGuardLink(IslandGuardSet guards, RecordsViewModel records)
    {
        ArgumentNullException.ThrowIfNull(guards);
        ArgumentNullException.ThrowIfNull(records);
        _guards = guards.AddSource();
        _records = records;
        records.PropertyChanged += OnRecordsChanged;
    }

    public void Dispose()
    {
        _records.PropertyChanged -= OnRecordsChanged;
        _guards.Dispose();
    }

    private void OnRecordsChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(RecordsViewModel.IsDialogOpen))
            _guards.Set(new IslandGuards { DialogOpen = _records.IsDialogOpen });
    }
}
