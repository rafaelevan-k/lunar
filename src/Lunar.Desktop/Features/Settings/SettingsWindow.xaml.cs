using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;

namespace Lunar.Desktop.Features.Settings;

/// <summary>
/// The Settings window (FE-23): an ordinary window with full keyboard focus (the island cannot host text or choices, ADR-0007). It only
/// shows <see cref="SettingsViewModel"/>; it saves, reads and decides nothing itself. Escape closes it; it refreshes the display list
/// whenever it is brought forward, so a monitor plugged in meanwhile appears.
/// </summary>
/// <remarks>The categories are in the order of <see cref="SettingsCategory"/> (ADR-0040).</remarks>
public partial class SettingsWindow : Window
{
    public SettingsWindow()
    {
        InitializeComponent();
        _pages = [GeneralPage, IslandPage, AppearancePage, NoticesPage, ConverterPage, TranslationPage, PrivacyPage, UpdatesPage];
        Categories.SelectionChanged += OnCategoryChanged;
        Select(SettingsCategory.General);
        Activated += OnActivated;
        PreviewKeyDown += OnPreviewKeyDown;
        PreviewGotKeyboardFocus += OnPreviewGotKeyboardFocus;
        Closed += OnClosed;
        DataContextChanged += OnDataContextChanged;
        Loaded += (_, _) => ApplySoftPalette();
    }

    private readonly FrameworkElement[] _pages;
    private ResourceDictionary? _soft;
    private INotifyPropertyChanged? _source;

    /// <summary>Shows one category.</summary>
    internal void Select(SettingsCategory category) => Categories.SelectedIndex = (int)category;

    /// <summary>Shows the category that an element is in, if it is in one. For tests.</summary>
    internal void Reveal(DependencyObject element)
    {
        for (DependencyObject? node = element; node is not null; node = LogicalTreeHelper.GetParent(node))
        {
            if (Array.IndexOf(_pages, node) is >= 0 and var index)
                Categories.SelectedIndex = index;
        }
    }

    private void OnCategoryChanged(object sender, SelectionChangedEventArgs e)
    {
        for (var i = 0; i < _pages.Length; i++)
            _pages[i].Visibility = i == Categories.SelectedIndex ? Visibility.Visible : Visibility.Collapsed;
        ContentScroll.ScrollToTop();
    }

    /// <summary>The soft palette in use ("Dark" or "Light"), or null in High Contrast or before it is loaded. For tests.</summary>
    internal string? SoftPalette { get; private set; }

    /// <summary>
    /// The Settings window uses its own soft black and white (2026-11-18, the owner's request): charcoal or paper grey, never near-black with pure
    /// white. Which of the two follows the theme the rest of Lunar uses, read from the app's background colour; High Contrast keeps Windows' colours.
    /// The choice is made again after every settings change, because the theme may just have changed.
    /// </summary>
    internal void ApplySoftPalette()
    {
        if (_soft is not null)
        {
            Resources.MergedDictionaries.Remove(_soft);
            _soft = null;
            SoftPalette = null;
        }

        if (SystemParameters.HighContrast)
            return;
        var dark = System.Windows.Application.Current?.TryFindResource("Lunar.Color.Background") is not Color background || Luminance(background) < 0.5;
        var name = dark ? "Dark" : "Light";
        try
        {
            _soft = new ResourceDictionary { Source = new Uri($"/Lunar.Desktop;component/Themes/Colors.Settings.{name}.xaml", UriKind.Relative) };
        }
        catch (Exception ex) when (ex is System.IO.IOException or InvalidOperationException or System.Windows.Markup.XamlParseException)
        {
            return; // without its palette the window keeps the Lunar one
        }

        Resources.MergedDictionaries.Add(_soft);
        SoftPalette = name;
    }

    private static double Luminance(Color c) => ((0.2126 * c.R) + (0.7152 * c.G) + (0.0722 * c.B)) / 255.0;

    private void OnDataContextChanged(object sender, DependencyPropertyChangedEventArgs e)
    {
        if (_source is not null)
            _source.PropertyChanged -= OnModelChanged;
        _source = e.NewValue as INotifyPropertyChanged;
        if (_source is not null)
            _source.PropertyChanged += OnModelChanged;
    }

    // After the theme applier has swapped the app's palette for this change.
    private void OnModelChanged(object? sender, PropertyChangedEventArgs e) =>
        Dispatcher.BeginInvoke(DispatcherPriority.Background, () =>
        {
            ApplySoftPalette();
            RestoreFocus();
        });

    private (ItemsControl List, string Name, int Row)? _focused;

    // Every saved change builds the lists again, which would drop the keyboard out of the list it was in. Remember the button by its name.
    private void OnPreviewGotKeyboardFocus(object sender, KeyboardFocusChangedEventArgs e)
    {
        if (ReferenceEquals(e.NewFocus, this))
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

    private void RestoreFocus()
    {
        if (_focused is not { } was || !IsActive || Keyboard.FocusedElement is ButtonBase { IsVisible: true } or TextBoxBase)
            return;
        var buttons = ButtonsIn(was.List).ToList();
        var same = buttons.FirstOrDefault(b => b.IsEnabled && NameOf(b) == was.Name);

        // The button may have reached the end of the list and be off now: then the next one in that row that works.
        same ??= was.Row >= 0 && buttons.FindIndex(b => NameOf(b) == was.Name) is >= 0 and var at
            ? buttons.Skip(at).Concat(buttons.Take(at).Reverse()).FirstOrDefault(b => b.IsEnabled)
            : null;
        same?.Focus();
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

    private SettingsViewModel? Model => DataContext as SettingsViewModel;

    private void OnActivated(object? sender, EventArgs e) => Model?.RefreshDisplays();

    private void OnPreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape && !e.Handled && e.OriginalSource is not Controls.ShortcutBox { IsRecording: true })
        {
            e.Handled = true;
            Close();
        }
    }

    private void OnClosed(object? sender, EventArgs e)
    {
        Activated -= OnActivated;
        Categories.SelectionChanged -= OnCategoryChanged;
        PreviewKeyDown -= OnPreviewKeyDown;
        PreviewGotKeyboardFocus -= OnPreviewGotKeyboardFocus;
        Closed -= OnClosed;
        DataContextChanged -= OnDataContextChanged;
        if (_source is not null)
            _source.PropertyChanged -= OnModelChanged;
    }
}
