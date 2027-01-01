using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using Lunar.Application.Abstractions.Shell;
using Lunar.Application.Shell.Models;
using Lunar.Desktop.Glass;
using Lunar.Desktop.Resources;
using Lunar.Desktop.Shell;

namespace Lunar.Desktop.Features.Dock;

/// <summary>
/// The dock's window (ADR-0049, FE-71). Window mechanics only: it is placed where <see cref="DockPart"/> says, draws the glass and never takes the
/// keyboard by itself: only when the user calls it, or opens a menu of it. Then the app the user came from gets the keyboard back.
/// </summary>
public partial class DockWindow : Window
{
    private const int WmMouseActivate = 0x0021;
    private const int NoActivate = 3;

    private GlassBackdrop? _behind;
    private HwndSource? _source;
    private bool _solid;
    private DockViewModel? _model;
    private ContextMenu? _menu;
    private bool _leaves;

    public DockWindow()
    {
        InitializeComponent();
        Height = DockLayout.WindowHeight;
        SourceInitialized += OnSourceInitialized;
        LocationChanged += (_, _) => FollowBehind();
        SizeChanged += (_, _) => FollowBehind();
        IsVisibleChanged += (_, _) => FollowBehind();
        DpiChanged += (_, _) => FollowBehind();
        Closed += OnClosed;
        DataContextChanged += OnModelChanged;
        PreviewKeyDown += OnKey;
        ContextMenuOpening += OnMenuAsked;
        Deactivated += (_, _) => Previous?.Forget();
    }

    /// <summary>Gives the keyboard back to the app the user came from; null in tests.</summary>
    internal IForegroundReturn? Previous { get; init; }

    /// <summary>The menu that is open, or null.</summary>
    internal ContextMenu? Menu => _menu;

    /// <summary>The button of a place, or null while it is not laid out.</summary>
    internal Button? ButtonOf(DockPlace place) =>
        Row.ItemContainerGenerator.ContainerFromItem(place) is ContentPresenter presenter && VisualTreeHelper.GetChildrenCount(presenter) > 0
            ? VisualTreeHelper.GetChild(presenter, 0) as Button
            : null;

    /// <summary>The user called the dock by its shortcut: the keyboard comes here, or goes back when it is here already.</summary>
    internal void TakeKeyboard()
    {
        if (IsActive)
        {
            GiveKeyboardBack();
            return;
        }

        Call(_model?.Places.Count > 1 ? _model.Places[1] : _model?.Places.FirstOrDefault());
    }

    private void Call(DockPlace? place)
    {
        if (!IsVisible)
            return;
        Previous?.Remember();
        Activate();
        if (place is not null)
            ButtonOf(place)?.Focus();
    }

    private void GiveKeyboardBack()
    {
        if (!IsActive)
            return;
        Keyboard.ClearFocus();
        Previous?.Return();
    }

    /// <summary>The widest the glass may get.</summary>
    internal double MaxPaneWidth
    {
        get => Pane.MaxWidth;
        set => Pane.MaxWidth = value;
    }

    internal GlassPane Glass => Pane;

    /// <summary>The width the window needs for the glass as it is now and the room around it.</summary>
    internal double WantedWidth()
    {
        Pane.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
        return Math.Ceiling(Pane.DesiredSize.Width) + (2 * DockLayout.Room);
    }

    /// <summary>Where the picture behind the glass comes from. Call once; the window disposes it.</summary>
    internal void Attach(GlassBackdrop behind)
    {
        _behind = behind;
        Pane.Behind = behind;
        FollowBehind();
    }

    internal void SetLook(int transparency, bool solid)
    {
        _solid = solid;
        Pane.IsSolid = solid;
        Pane.Transparency = transparency;
        FollowBehind();
    }

    internal void MoveTo(PixelRect rect, double width)
    {
        if (Width != width)
            Width = width;
        var dpi = System.Windows.Media.VisualTreeHelper.GetDpi(this);
        var (left, top) = IslandPositionController.ToWindowOrigin(rect, dpi.DpiScaleX, dpi.DpiScaleY);
        if (Left != left)
            Left = left;
        if (Top != top)
            Top = top;
        FollowBehind();
    }

    // All of the strip the glass can be in, so the picture stays the same one while the glass gets wider or narrower.
    private void FollowBehind()
    {
        if (_behind is null)
            return;
        if (!IsVisible || _solid)
            _behind.Pause();
        else
            _behind.Follow(new Rect(0, ActualHeight - DockLayout.Below - DockLayout.PaneHeight, ActualWidth, DockLayout.PaneHeight), GlassLook.Blur(Pane.Transparency));
    }

    private void OnSourceInitialized(object? sender, EventArgs e)
    {
        var handle = new WindowInteropHelper(this).Handle;
        NonActivatingWindowStyle.Apply(handle);
        _source = HwndSource.FromHwnd(handle);
        _source?.AddHook(OnMessage);
    }

    private static IntPtr OnMessage(IntPtr hwnd, int message, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (message != WmMouseActivate)
            return IntPtr.Zero;
        handled = true;
        return NoActivate;
    }

    private void OnModelChanged(object sender, DependencyPropertyChangedEventArgs e)
    {
        if (_model is not null)
            _model.MoreWanted -= OnMoreWanted;
        _model = e.NewValue as DockViewModel;
        if (_model is not null)
            _model.MoreWanted += OnMoreWanted;
    }

    private void OnKey(object sender, KeyEventArgs e)
    {
        if (_menu is not null || _model is not { } model)
            return;
        switch (e.Key)
        {
            case Key.Escape:
                GiveKeyboardBack();
                break;
            case Key.Left or Key.Right when Keyboard.Modifiers == ModifierKeys.None:
                Step(model, e.Key == Key.Right ? 1 : -1);
                break;
            case Key.Home:
                ButtonOf(model.Places[0])?.Focus();
                break;
            case Key.End:
                ButtonOf(model.Places[^1])?.Focus();
                break;
            default:
                return;
        }

        e.Handled = true;
    }

    // From one icon to the next, and from the last to the first.
    private void Step(DockViewModel model, int by)
    {
        var at = Keyboard.FocusedElement is Button { Content: DockPlace place } ? model.Places.IndexOf(place) : -1;
        var count = model.Places.Count;
        ButtonOf(model.Places[at < 0 ? 0 : (at + by + count) % count])?.Focus();
    }

    // A right click, the menu key or Shift + F10 on an app.
    private void OnMenuAsked(object sender, ContextMenuEventArgs e)
    {
        e.Handled = true;
        for (var at = e.OriginalSource as DependencyObject; at is not null and not Window; at = VisualTreeHelper.GetParent(at))
        {
            if (at is Button { Content: AppPlace place } button)
            {
                OpenMenu(button, MenuOf(place));
                return;
            }
        }
    }

    internal void OpenMenuOf(AppPlace place)
    {
        if (ButtonOf(place) is { } button)
            OpenMenu(button, MenuOf(place));
    }

    private void OnMoreWanted()
    {
        if (_model is { } model && ButtonOf(model.Places[^1]) is { } button)
            OpenMenu(button, model.Hidden.Select(place => Item(place.Name, () => model.Click(place), leaves: true, place)));
    }

    private IEnumerable<MenuItem> MenuOf(AppPlace place)
    {
        yield return Item(Strings.Get(place.App.IsPinned ? "Dock.Unpin" : "Dock.Pin"), () => _model?.TogglePin(place));
    }

    /// <param name="leaves">The user goes to another window by this, so the keyboard is not given back.</param>
    private MenuItem Item(string text, Action chosen, bool leaves = false, AppPlace? place = null)
    {
        var item = new MenuItem
        {
            Header = text,
            Style = (Style)FindResource("DockMenuItem"),
            Icon = place?.Picture is { } picture ? new Image { Source = picture, Width = 20, Height = 20 } : null
        };
        AutomationProperties.SetName(item, place?.AccessibleName ?? text);
        item.Click += (_, _) =>
        {
            _leaves = leaves;
            chosen();
        };
        return item;
    }

    // A menu needs the keyboard, also to close when the user clicks elsewhere.
    private void OpenMenu(Button at, IEnumerable<MenuItem> items)
    {
        if (_menu is not null)
            _menu.IsOpen = false;
        if (!IsActive)
            Call(at.Content as DockPlace);
        var byKeyboard = at.IsKeyboardFocused && Mouse.RightButton == MouseButtonState.Released && !at.IsMouseOver;
        var menu = new ContextMenu { Style = (Style)FindResource("DockMenu"), PlacementTarget = at, Placement = PlacementMode.Custom, CustomPopupPlacementCallback = Above };
        foreach (var item in items)
            menu.Items.Add(item);
        _leaves = false;
        _menu = menu;
        menu.Closed += (_, _) =>
        {
            if (_menu == menu)
                _menu = null;
            // After the click of an item has been worked on. Somebody who came by keyboard stays on the icon.
            Dispatcher.BeginInvoke(() =>
            {
                if (_menu is not null || !IsActive)
                    return;
                if (_leaves || !byKeyboard)
                {
                    if (_leaves)
                        Previous?.Forget();
                    else
                        GiveKeyboardBack();
                }
                else
                {
                    at.Focus();
                }
            }, System.Windows.Threading.DispatcherPriority.Background);
        };
        menu.Opened += (_, _) => (menu.Items.Count > 0 ? menu.Items[0] as MenuItem : null)?.Focus();
        menu.IsOpen = true;
    }

    private static CustomPopupPlacement[] Above(Size popup, Size target, Point offset) =>
        [new CustomPopupPlacement(new Point((target.Width - popup.Width) / 2, -popup.Height - (DockLayout.Padding + DockLayout.Above)), PopupPrimaryAxis.Horizontal)];

    private void OnClosed(object? sender, EventArgs e)
    {
        if (_model is not null)
            _model.MoreWanted -= OnMoreWanted;
        _model = null;
        _source?.RemoveHook(OnMessage);
        Pane.Behind = null;
        _behind?.Dispose();
        _behind = null;
    }
}
