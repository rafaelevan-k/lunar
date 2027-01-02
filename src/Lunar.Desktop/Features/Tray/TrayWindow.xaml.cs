using System.ComponentModel;
using System.Windows;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using Lunar.Application.Settings.Models;
using Lunar.Desktop.Glass;

namespace Lunar.Desktop.Features.Tray;

/// <summary>The panel of the floating tray with the clock and the icons (ADR-0049, ADR-0050).</summary>
public partial class TrayWindow : TrayPanelWindow
{
    private const double FullCharge = 18;

    public TrayWindow()
    {
        InitializeComponent();
        Prepare(TrayLayout.WindowWidth);
        DataContextChanged += (_, e) =>
        {
            if (e.OldValue is INotifyPropertyChanged old)
                old.PropertyChanged -= OnModelChanged;
            if (e.NewValue is INotifyPropertyChanged model)
                model.PropertyChanged += OnModelChanged;
            ShowCharge();
        };
    }

    internal override GlassPane Glass => Pane;

    private protected override FrameworkElement Row => Icons;

    internal override void SetCorner(TrayCorner corner)
    {
        base.SetCorner(corner);
        var upper = corner == TrayCorner.UpperRight;
        TallClock.Visibility = upper ? Visibility.Collapsed : Visibility.Visible;
        SlimClock.Visibility = upper ? Visibility.Visible : Visibility.Collapsed;
        ProblemPopup.Placement = upper ? PlacementMode.Bottom : PlacementMode.Top;
        ProblemPopup.VerticalOffset = upper ? 8 : -8;
        Arrow.LayoutTransform = upper ? new ScaleTransform(1, -1) : Transform.Identity; // to where the panel opens
    }

    /// <summary>The icon that a panel opens from.</summary>
    internal FrameworkElement IconOf(TrayFlyout flyout) => flyout switch
    {
        TrayFlyout.Downloads => DownloadsButton,
        TrayFlyout.Bluetooth => BluetoothButton,
        TrayFlyout.Wifi => WifiButton,
        TrayFlyout.Volume => VolumeButton,
        TrayFlyout.Battery => BatteryButton,
        _ => ClockButton
    };

    private void OnModelChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(TrayViewModel.BatteryPercent))
            ShowCharge();
    }

    private void ShowCharge() => Charge.Width = Math.Max(2, FullCharge * ((DataContext as TrayViewModel)?.BatteryPercent ?? 0) / 100);
}
