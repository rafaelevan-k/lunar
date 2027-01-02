using System.Windows;
using System.Windows.Controls;
using Lunar.Application.Settings.Models;
using Lunar.Desktop.Glass;

namespace Lunar.Desktop.Features.Tray;

/// <summary>The panel with RAM, CPU and GPU (ADR-0050).</summary>
public partial class UsageWindow : TrayPanelWindow
{
    public UsageWindow()
    {
        InitializeComponent();
        Prepare(TrayLayout.UsageWindowWidth);
    }

    internal override GlassPane Glass => Pane;

    private protected override FrameworkElement Row => Loads;

    internal override void SetCorner(TrayCorner corner)
    {
        base.SetCorner(corner);
        Loads.ItemTemplate = (DataTemplate)FindResource(corner == TrayCorner.UpperRight ? "SlimLoad" : "Load");
    }
}
