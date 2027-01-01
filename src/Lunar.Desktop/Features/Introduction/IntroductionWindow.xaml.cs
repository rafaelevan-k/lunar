using System.ComponentModel;
using System.Windows;
using System.Windows.Automation.Peers;
using System.Windows.Input;
using System.Windows.Threading;
using Lunar.Desktop.Behaviors;
using Lunar.Desktop.Features.Settings;
using Lunar.Desktop.Themes;

namespace Lunar.Desktop.Features.Introduction;

/// <summary>
/// The introduction (ADR-0039): an ordinary window with the keyboard, because the island never takes it. It only shows
/// <see cref="IntroductionViewModel"/>. Escape, Skip, Done and the close button all end it.
/// </summary>
public partial class IntroductionWindow : Window
{
    private readonly SoftPalette _palette;
    private readonly ChoiceFocus _focus;
    private readonly IntroductionViewModel _model;

    public IntroductionWindow(IntroductionViewModel model)
    {
        ArgumentNullException.ThrowIfNull(model);
        InitializeComponent();
        DataContext = _model = model;
        _palette = new SoftPalette(this);
        _focus = new ChoiceFocus(this);
        Loaded += OnLoaded;
        PreviewKeyDown += OnPreviewKeyDown;
        Closed += OnClosed;
        model.Finished += Close;
        model.StepChanged += OnStepChanged;
        model.PropertyChanged += OnModelChanged;
    }

    /// <summary>Set before the window is shown: the title bar then has the colour of the window.</summary>
    internal Lunar.Application.Abstractions.Shell.IWindowFrame? Frame
    {
        set => _palette.Frame = value;
    }

    private void OnLoaded(object sender, RoutedEventArgs e)
    {
        ApplyPalettes();
        NextButton.Focus();
    }

    private void ApplyPalette()
    {
        _palette.Apply();
        Motion.SetReduceMotion(this, _model.Settings.ReduceMotion || !SystemParameters.ClientAreaAnimation);
    }

    private void ApplyPalettes()
    {
        ApplyPalette();
        Picture.Resources.MergedDictionaries.Clear();
        if (SystemParameters.HighContrast)
            return;
        foreach (var dictionary in IslandPalette.Load())
            Picture.Resources.MergedDictionaries.Add(dictionary); // the island in the picture is black in every theme, like the real one
    }

    private void OnStepChanged()
    {
        ContentScroll.ScrollToTop();
        NextButton.Focus(); // Back may just have gone away
        UIElementAutomationPeer.CreatePeerForElement(Heading)?.RaiseAutomationEvent(AutomationEvents.LiveRegionChanged);
    }

    // After the theme applier has swapped the app's palette for a change made in the last step.
    private void OnModelChanged(object? sender, PropertyChangedEventArgs e) =>
        Dispatcher.BeginInvoke(DispatcherPriority.Background, () =>
        {
            ApplyPalette();
            _focus.Restore();
        });

    private void OnPreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Escape || e.Handled)
            return;
        e.Handled = true;
        Close();
    }

    private void OnClosed(object? sender, EventArgs e)
    {
        Loaded -= OnLoaded;
        PreviewKeyDown -= OnPreviewKeyDown;
        Closed -= OnClosed;
        _focus.Detach();
        _model.Finished -= Close;
        _model.StepChanged -= OnStepChanged;
        _model.PropertyChanged -= OnModelChanged;
    }
}
