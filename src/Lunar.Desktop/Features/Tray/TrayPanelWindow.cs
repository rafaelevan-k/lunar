using System.Windows;
using System.Windows.Controls;
using Lunar.Application.Settings.Models;
using Lunar.Desktop.Glass;

namespace Lunar.Desktop.Features.Tray;

/// <summary>
/// One panel of the floating tray in its corner (ADR-0050). At the lower edge it is as high as the dock, at the upper edge as slim as the closed island.
/// Window mechanics only; <see cref="TrayPart"/> says where it stands.
/// </summary>
public abstract class TrayPanelWindow : GlassWindow
{
    public static readonly DependencyProperty IsSlimProperty = DependencyProperty.Register(nameof(IsSlim), typeof(bool), typeof(TrayPanelWindow), new FrameworkPropertyMetadata(false));

    private protected TrayPanelWindow()
    {
    }

    /// <summary>The panel is at the upper edge: everything in one line.</summary>
    public bool IsSlim { get => (bool)GetValue(IsSlimProperty); private set => SetValue(IsSlimProperty, value); }

    /// <summary>What the panel shows, with the height of the panel.</summary>
    private protected abstract FrameworkElement Row { get; }

    private protected override Rect GlassArea => Glass.ActualWidth > 0 ? Glass.TransformToAncestor(this).TransformBounds(new Rect(Glass.RenderSize)) : Rect.Empty;

    /// <summary>Call once, after the content exists.</summary>
    private protected void Prepare(double width)
    {
        Width = width;
        Height = TrayLayout.WindowHeight;
        Glass.SizeChanged += (_, _) => FollowBehind();
        Closed += (_, _) => DataContext = null;
        SetCorner(TrayCorner.LowerRight);
    }

    internal virtual void SetCorner(TrayCorner corner)
    {
        var upper = corner == TrayCorner.UpperRight;
        IsSlim = upper;
        Row.Height = TrayLayout.PaneHeight(corner);
        Glass.Radius = upper ? TrayLayout.SlimHeight / 2 : Dock.DockLayout.Radius;
        Glass.VerticalAlignment = upper ? VerticalAlignment.Top : VerticalAlignment.Bottom;
    }
}
