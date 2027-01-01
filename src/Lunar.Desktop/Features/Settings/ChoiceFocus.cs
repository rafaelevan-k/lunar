using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;

namespace Lunar.Desktop.Features.Settings;

/// <summary>
/// Keeps the keyboard where it was in a window whose lists of choices are built again after every saved change, which would otherwise drop it
/// out of the list. The button is remembered by its name.
/// </summary>
internal sealed class ChoiceFocus
{
    private readonly Window _window;
    private (ItemsControl List, string Name, int Row)? _focused;

    internal ChoiceFocus(Window window)
    {
        _window = window;
        window.PreviewGotKeyboardFocus += OnPreviewGotKeyboardFocus;
    }

    internal void Detach() => _window.PreviewGotKeyboardFocus -= OnPreviewGotKeyboardFocus;

    internal void Restore()
    {
        if (_focused is not { } was || !_window.IsActive || Keyboard.FocusedElement is ButtonBase { IsVisible: true } or TextBoxBase)
            return;
        var buttons = ButtonsIn(was.List).ToList();
        var same = buttons.FirstOrDefault(b => b.IsEnabled && NameOf(b) == was.Name);

        // The button may have reached the end of the list and be off now: then the next one in that row that works.
        same ??= was.Row >= 0 && buttons.FindIndex(b => NameOf(b) == was.Name) is >= 0 and var at
            ? buttons.Skip(at).Concat(buttons.Take(at).Reverse()).FirstOrDefault(b => b.IsEnabled)
            : null;
        same?.Focus();
    }

    private void OnPreviewGotKeyboardFocus(object sender, KeyboardFocusChangedEventArgs e)
    {
        if (ReferenceEquals(e.NewFocus, _window))
            return; // WPF puts the focus here when the button it was on went away
        _focused = null;
        if (e.NewFocus is not ButtonBase button)
            return;
        for (DependencyObject? node = button; node is not null; node = VisualTreeHelper.GetParent(node))
        {
            if (VisualTreeHelper.GetParent(node) is { } parent && ItemsControl.GetItemsOwner(parent as Panel) is { } list && node is ContentPresenter row)
            {
                _focused = (list, NameOf(button), list.ItemContainerGenerator.IndexFromContainer(row));
                return;
            }
        }
    }

    private static string NameOf(ButtonBase button) =>
        System.Windows.Automation.AutomationProperties.GetName(button) is { Length: > 0 } name ? name : button is Controls.IconButton icon ? icon.Label ?? "" : "";

    private static IEnumerable<ButtonBase> ButtonsIn(DependencyObject root)
    {
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
        {
            var child = VisualTreeHelper.GetChild(root, i);
            if (child is ButtonBase button)
                yield return button;
            foreach (var inner in ButtonsIn(child))
                yield return inner;
        }
    }
}
