using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using Lunar.Application.Abstractions.Shell;
using Lunar.Desktop.Behaviors;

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
        // On a small or strongly scaled screen the window still fits.
        Width = Math.Max(MinWidth, Math.Min(Width, SystemParameters.WorkArea.Width - 24));
        Height = Math.Max(MinHeight, Math.Min(Height, SystemParameters.WorkArea.Height - 24));
        _palette = new SoftPalette(this);
        _focus = new ChoiceFocus(this);
        _pages = [GeneralPage, IslandPage, DockPage, TrayPage, AppearancePage, NoticesPage, ConverterPage, TranslationPage, PrivacyPage, UpdatesPage];
        Categories.SelectionChanged += OnCategoryChanged;
        Select(SettingsCategory.General);
        Activated += OnActivated;
        PreviewKeyDown += OnPreviewKeyDown;
        Closed += OnClosed;
        DataContextChanged += OnDataContextChanged;
        Loaded += (_, _) => ApplySoftPalette();
    }

    private static readonly TimeSpan PageTime = TimeSpan.FromMilliseconds(180);
    private static readonly IEasingFunction PageEase = Frozen(new CubicEase { EasingMode = EasingMode.EaseOut });

    private readonly FrameworkElement[] _pages;
    private readonly SoftPalette _palette;
    private readonly ChoiceFocus _focus;
    private INotifyPropertyChanged? _source;

    /// <summary>Set before the window is shown: the title bar then has the colour of the window.</summary>
    internal IWindowFrame? Frame
    {
        set => _palette.Frame = value;
    }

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
        if (IsVisible && Categories.SelectedIndex >= 0 && !Motion.GetReduceMotion(this))
            Enter(_pages[Categories.SelectedIndex]);
    }

    // The new page comes up a little and appears (FE-68). It can be used from the first moment: only how it is drawn moves.
    private static void Enter(FrameworkElement page)
    {
        var rise = new TranslateTransform();
        page.RenderTransform = rise;
        rise.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(10, 0, PageTime) { EasingFunction = PageEase, FillBehavior = FillBehavior.Stop });
        page.BeginAnimation(OpacityProperty, new DoubleAnimation(0.2, 1, PageTime) { EasingFunction = PageEase, FillBehavior = FillBehavior.Stop });
    }

    /// <summary>The soft palette in use ("Dark" or "Light"), or null in High Contrast or before it is loaded. For tests.</summary>
    internal string? SoftPalette => _palette.Name;

    /// <summary>The choice is made again after every settings change, because the theme may just have changed.</summary>
    internal void ApplySoftPalette()
    {
        _palette.Apply();
        Motion.SetReduceMotion(this, Model?.ReduceMotion == true || !SystemParameters.ClientAreaAnimation);
    }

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
            _focus.Restore();
        });

    private static IEasingFunction Frozen(EasingFunctionBase ease)
    {
        ease.Freeze();
        return ease;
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
        _focus.Detach();
        Closed -= OnClosed;
        DataContextChanged -= OnDataContextChanged;
        if (_source is not null)
            _source.PropertyChanged -= OnModelChanged;
    }
}
