using System.ComponentModel;
using System.Windows;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using Lunar.Application.Settings.Models;
using Lunar.Desktop.Glass;

namespace Lunar.Desktop.Features.Tray;

/// <summary>The window of the floating tray (ADR-0049, FE-80). Window mechanics only; <see cref="TrayPart"/> says where it stands.</summary>
public partial class TrayWindow : GlassWindow
{
    private const double FullCharge = 18;

    public TrayWindow()
    {
        InitializeComponent();
        Width = TrayLayout.WindowWidth;
        Height = TrayLayout.WindowHeight;
        Pane.SizeChanged += (_, _) => FollowBehind();
        DataContextChanged += (_, e) =>
        {
            if (e.OldValue is INotifyPropertyChanged old)
                old.PropertyChanged -= OnModelChanged;
            if (e.NewValue is INotifyPropertyChanged model)
                model.PropertyChanged += OnModelChanged;
            ShowCharge();
        };
        Closed += (_, _) => DataContext = null;
    }

    internal override GlassPane Glass => Pane;

    private protected override Rect GlassArea => Pane.ActualWidth > 0 ? Pane.TransformToAncestor(this).TransformBounds(new Rect(Pane.RenderSize)) : Rect.Empty;

    internal void SetCorner(TrayCorner corner)
    {
        var upper = corner == TrayCorner.UpperRight;
        Pane.VerticalAlignment = upper ? VerticalAlignment.Top : VerticalAlignment.Bottom;
        System.Windows.Controls.DockPanel.SetDock(DownloadBars, upper ? System.Windows.Controls.Dock.Bottom : System.Windows.Controls.Dock.Top); // the clock stays where it is
        ProblemPopup.Placement = upper ? PlacementMode.Bottom : PlacementMode.Top;
        ProblemPopup.VerticalOffset = upper ? 8 : -8;
        Arrow.LayoutTransform = upper ? new ScaleTransform(1, -1) : Transform.Identity; // to where the panel opens
    }

    private void OnModelChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(TrayViewModel.BatteryPercent))
            ShowCharge();
    }

    private void ShowCharge() => Charge.Width = Math.Max(2, FullCharge * ((DataContext as TrayViewModel)?.BatteryPercent ?? 0) / 100);
}
