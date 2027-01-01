using System.Windows;
using System.Windows.Controls;

namespace Lunar.Desktop.Controls;

/// <summary>
/// One of a few choices that saves itself through its command. A plain radio button runs its command only for a click: a screen reader that selects it
/// through UI Automation would mark it and save nothing. This one runs the command for that too (FE-67).
/// </summary>
public class ChoiceButton : RadioButton
{
    private bool _clicking;
    private bool _binding;

    /// <summary>What the settings say; the button follows it.</summary>
    public static readonly DependencyProperty IsChosenProperty = DependencyProperty.Register(
        nameof(IsChosen), typeof(bool), typeof(ChoiceButton), new PropertyMetadata(false, (d, e) => ((ChoiceButton)d).Follow((bool)e.NewValue)));

    public bool IsChosen
    {
        get => (bool)GetValue(IsChosenProperty);
        set => SetValue(IsChosenProperty, value);
    }

    protected override void OnClick()
    {
        _clicking = true;
        try
        {
            base.OnClick();
        }
        finally
        {
            _clicking = false;
        }
    }

    protected override void OnChecked(RoutedEventArgs e)
    {
        base.OnChecked(e);
        if (!_clicking && !_binding && Command is { } command && command.CanExecute(CommandParameter))
            command.Execute(CommandParameter);
    }

    private void Follow(bool chosen)
    {
        _binding = true;
        try
        {
            SetCurrentValue(IsCheckedProperty, chosen);
        }
        finally
        {
            _binding = false;
        }
    }
}
