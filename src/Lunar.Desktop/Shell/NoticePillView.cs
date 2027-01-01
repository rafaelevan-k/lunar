using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace Lunar.Desktop.Shell;

/// <summary>What the closed island says for a moment.</summary>
/// <param name="Glyph">A symbol of Segoe Fluent Icons.</param>
/// <param name="Words">The words, cut with an ellipsis when they are long. With a level they are only spoken.</param>
/// <param name="Detail">A short value at the right: a charge, a count; null for none, and the words stand in the middle.</param>
/// <param name="Level">0 to 1 draws a level line in place of the words.</param>
/// <param name="IsWarning">The symbol takes the error colour; the words say the same.</param>
public sealed record PillMessage(string Glyph, string Words, string? Detail = null, double? Level = null, bool IsWarning = false)
{
    public string Spoken => string.IsNullOrEmpty(Detail) ? Words : Words + ", " + Detail;
}

/// <summary>
/// A symbol and a few words that take the closed island's place for a moment: "Drop to convert" (ADR-0042) and the short notices (ADR-0038).
/// Presentation only; a click runs <see cref="Command"/>. UI thread only.
/// </summary>
public sealed class NoticePillView : UserControl
{
    private readonly Grid _row = new() { Margin = new Thickness(14, 0, 14, 0) };
    private readonly TextBlock _glyph = new() { FontSize = 14, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 8, 0) };
    private readonly TextBlock _words = new() { VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis };
    private readonly TextBlock _detail = new() { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(10, 0, 0, 0) };
    private readonly Border _track = new() { Height = 6, CornerRadius = new CornerRadius(3), VerticalAlignment = VerticalAlignment.Center };
    private readonly Border _level = new() { Height = 6, CornerRadius = new CornerRadius(3), HorizontalAlignment = HorizontalAlignment.Left };

    public NoticePillView()
    {
        Focusable = false;
        IsTabStop = false;
        Background = Brushes.Transparent; // the whole pill takes the click and the drop
        _glyph.FontFamily = new FontFamily("Segoe Fluent Icons, Segoe MDL2 Assets");
        _words.SetResourceReference(StyleProperty, "Lunar.Text.Body");
        _detail.SetResourceReference(StyleProperty, "Lunar.Text.Secondary");
        System.Windows.Documents.Typography.SetNumeralAlignment(_detail, FontNumeralAlignment.Tabular);
        _track.SetResourceReference(Border.BackgroundProperty, "Lunar.Brush.Control");
        _level.SetResourceReference(Border.BackgroundProperty, "Lunar.Brush.Accent");
        _track.Child = _level;
        _track.SizeChanged += (_, _) => ApplyLevel();

        _row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        _row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        _row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        foreach (var (element, column) in new (FrameworkElement, int)[] { (_glyph, 0), (_words, 1), (_track, 1), (_detail, 2) })
        {
            Grid.SetColumn(element, column);
            _row.Children.Add(element);
        }

        Content = _row;
        MouseLeftButtonUp += (_, _) => RequestClick();
    }

    /// <summary>Run by a click on the pill.</summary>
    public ICommand? Command { get; set; }

    /// <summary>What it says now.</summary>
    public PillMessage? Message { get; private set; }

    public void Show(PillMessage message)
    {
        ArgumentNullException.ThrowIfNull(message);
        Message = message;
        _glyph.Text = message.Glyph;
        _glyph.SetResourceReference(TextBlock.ForegroundProperty, message.IsWarning ? "Lunar.Brush.Error" : "Lunar.Brush.TextPrimary");
        _words.Text = message.Words;
        _words.Visibility = message.Level is null ? Visibility.Visible : Visibility.Collapsed;
        _track.Visibility = message.Level is null ? Visibility.Collapsed : Visibility.Visible;
        _detail.Text = message.Detail ?? string.Empty;
        _detail.Visibility = string.IsNullOrEmpty(message.Detail) ? Visibility.Collapsed : Visibility.Visible;
        _row.HorizontalAlignment = message.Level is null && string.IsNullOrEmpty(message.Detail) ? HorizontalAlignment.Center : HorizontalAlignment.Stretch;
        ApplyLevel();
        AutomationProperties.SetName(this, message.Spoken);
    }

    internal double LevelWidth => _level.Width;

    internal void RequestClick()
    {
        if (Command?.CanExecute(null) == true)
            Command.Execute(null);
    }

    private void ApplyLevel() => _level.Width = Math.Clamp(Message?.Level ?? 0, 0, 1) * _track.ActualWidth;
}
