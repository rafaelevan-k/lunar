using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;

namespace Lunar.Desktop.Shell;

/// <summary>
/// A symbol and a few words that take the closed island's place for a moment: "Drop to convert" (ADR-0042) and the short notices (ADR-0038).
/// Long words are cut with an ellipsis. Presentation only; a click runs <see cref="Command"/>. UI thread only.
/// </summary>
public sealed class NoticePillView : UserControl
{
    private readonly TextBlock _glyph = new() { FontSize = 14, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 8, 0) };
    private readonly TextBlock _words = new() { VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis };

    public NoticePillView()
    {
        Focusable = false;
        IsTabStop = false;
        Background = System.Windows.Media.Brushes.Transparent; // the whole pill takes the click and the drop
        _glyph.FontFamily = new System.Windows.Media.FontFamily("Segoe Fluent Icons, Segoe MDL2 Assets");
        _glyph.SetResourceReference(TextBlock.ForegroundProperty, "Lunar.Brush.TextPrimary");
        _words.SetResourceReference(StyleProperty, "Lunar.Text.Body");

        var row = new Grid { Margin = new Thickness(14, 0, 14, 0), HorizontalAlignment = HorizontalAlignment.Center };
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        Grid.SetColumn(_words, 1);
        row.Children.Add(_glyph);
        row.Children.Add(_words);
        Content = row;
        MouseLeftButtonUp += (_, _) => RequestClick();
    }

    /// <summary>Run by a click on the pill.</summary>
    public ICommand? Command { get; set; }

    internal string Words => _words.Text;

    public void Show(string glyph, string words)
    {
        _glyph.Text = glyph;
        _words.Text = words;
        AutomationProperties.SetName(this, words);
    }

    internal void RequestClick()
    {
        if (Command?.CanExecute(null) == true)
            Command.Execute(null);
    }
}
