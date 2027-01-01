using System.Windows.Input;
using Lunar.Application.Abstractions.Shell;
using Lunar.Desktop.Shell;

namespace Lunar.Desktop.Features.Dock;

/// <summary>What the dock shows and does. UI thread only.</summary>
internal sealed class DockViewModel : IDisposable
{
    public DockViewModel(IShellPanels panels)
    {
        ArgumentNullException.ThrowIfNull(panels);
        StartCommand = new RelayCommand(() => Task.Run(panels.OpenStart)); // a failure is logged by the adapter
    }

    /// <summary>Opens or closes the Start menu of Windows.</summary>
    public ICommand StartCommand { get; }

    public void Dispose()
    {
    }
}
