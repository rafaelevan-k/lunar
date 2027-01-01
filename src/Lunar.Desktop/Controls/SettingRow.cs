using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace Lunar.Desktop.Controls;

/// <summary>One setting: its name, what it does, and the control that changes it (FE-67, ADR-0048). The look is in Themes/SoftControls.xaml.</summary>
public sealed class SettingRow : ContentControl
{
    public static readonly DependencyProperty TitleProperty = DependencyProperty.Register(nameof(Title), typeof(string), typeof(SettingRow), new PropertyMetadata(string.Empty));
    public static readonly DependencyProperty HintProperty = DependencyProperty.Register(nameof(Hint), typeof(string), typeof(SettingRow), new PropertyMetadata(string.Empty));

    public SettingRow()
    {
        Focusable = false;
        IsTabStop = false;
    }

    public string Title
    {
        get => (string)GetValue(TitleProperty);
        set => SetValue(TitleProperty, value);
    }

    /// <summary>One or two sentences below the name; empty for none.</summary>
    public string Hint
    {
        get => (string)GetValue(HintProperty);
        set => SetValue(HintProperty, value);
    }
}

/// <summary>
/// Words and a control next to each other, or the control below the words where there is not enough room: longer languages, larger text and a narrow
/// window all end up here, so nothing is ever cut off. The first child is the words, the second the control.
/// </summary>
public sealed class SettingRowPanel : Panel
{
    private const double Gap = 20;
    private const double GapBelow = 8;
    private const double LeastWords = 180;

    /// <summary>The control is below the words. For tests.</summary>
    internal bool IsStacked { get; private set; }

    protected override Size MeasureOverride(Size availableSize)
    {
        if (InternalChildren.Count != 2)
            return base.MeasureOverride(availableSize);
        var (words, control) = (InternalChildren[0], InternalChildren[1]);
        control.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
        var width = availableSize.Width;
        if (double.IsInfinity(width))
        {
            words.Measure(availableSize);
            IsStacked = false;
            return new Size(words.DesiredSize.Width + Gap + control.DesiredSize.Width, Math.Max(words.DesiredSize.Height, control.DesiredSize.Height));
        }

        if (control.DesiredSize.Width <= 0)
        {
            words.Measure(availableSize);
            IsStacked = false;
            return new Size(width, words.DesiredSize.Height);
        }

        words.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
        var left = width - Gap - control.DesiredSize.Width;
        IsStacked = left < Math.Min(words.DesiredSize.Width, LeastWords);
        if (IsStacked)
        {
            words.Measure(new Size(width, double.PositiveInfinity));
            control.Measure(new Size(width, double.PositiveInfinity));
            return new Size(width, words.DesiredSize.Height + GapBelow + control.DesiredSize.Height);
        }

        words.Measure(new Size(left, double.PositiveInfinity));
        return new Size(width, Math.Max(words.DesiredSize.Height, control.DesiredSize.Height));
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        if (InternalChildren.Count != 2)
            return base.ArrangeOverride(finalSize);
        var (words, control) = (InternalChildren[0], InternalChildren[1]);
        var (w, c) = (words.DesiredSize, control.DesiredSize);
        if (IsStacked)
        {
            words.Arrange(new Rect(0, 0, finalSize.Width, w.Height));
            control.Arrange(new Rect(0, w.Height + GapBelow, Math.Min(c.Width, finalSize.Width), c.Height));
            return finalSize;
        }

        var room = c.Width > 0 ? Math.Max(0, finalSize.Width - Gap - c.Width) : finalSize.Width;
        words.Arrange(new Rect(0, Math.Max(0, (finalSize.Height - w.Height) / 2), room, w.Height));
        control.Arrange(new Rect(finalSize.Width - c.Width, Math.Max(0, (finalSize.Height - c.Height) / 2), c.Width, c.Height));
        return finalSize;
    }
}

/// <summary>Settings below each other with a thin line between the ones that are shown.</summary>
public sealed class SettingGroup : Panel
{
    public static readonly DependencyProperty SeparatorProperty = DependencyProperty.Register(
        nameof(Separator), typeof(Brush), typeof(SettingGroup), new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));

    private readonly List<double> _lines = [];

    public Brush? Separator
    {
        get => (Brush?)GetValue(SeparatorProperty);
        set => SetValue(SeparatorProperty, value);
    }

    /// <summary>Where the lines are, from the top. For tests.</summary>
    internal IReadOnlyList<double> Lines => _lines;

    protected override Size MeasureOverride(Size availableSize)
    {
        double width = 0, height = 0;
        var count = 0;
        foreach (UIElement child in InternalChildren)
        {
            child.Measure(new Size(availableSize.Width, double.PositiveInfinity));
            if (child.DesiredSize.Height <= 0)
                continue;
            count++;
            width = Math.Max(width, child.DesiredSize.Width);
            height += child.DesiredSize.Height;
        }

        return new Size(width, height + Math.Max(0, count - 1));
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        _lines.Clear();
        double y = 0;
        foreach (UIElement child in InternalChildren)
        {
            var height = child.DesiredSize.Height;
            if (height > 0 && y > 0)
                _lines.Add(y++);
            child.Arrange(new Rect(0, y, finalSize.Width, height));
            y += height;
        }

        InvalidateVisual();
        return finalSize;
    }

    protected override void OnRender(DrawingContext dc)
    {
        ArgumentNullException.ThrowIfNull(dc);
        base.OnRender(dc);
        if (Separator is not { } brush)
            return;
        var scale = VisualTreeHelper.GetDpi(this).DpiScaleY;
        foreach (var line in _lines)
            dc.DrawRectangle(brush, null, new Rect(0, Math.Round(line * scale) / scale, RenderSize.Width, 1 / scale));
    }
}
