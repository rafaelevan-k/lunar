using System.Windows.Input;

namespace Lunar.Desktop.Features.Settings;

/// <summary>One page in the page list (ADR-0041): its name, whether it is shown, and what its buttons do.</summary>
public sealed record PageChoice(
    IslandPage Page, string Label, bool IsVisible, ICommand ToggleCommand, ICommand UpCommand, ICommand DownCommand, string UpName, string DownName, string ShowName);
