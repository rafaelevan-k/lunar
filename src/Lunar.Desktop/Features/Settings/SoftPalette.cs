using System.Windows;
using System.Windows.Media;
using Lunar.Application.Abstractions.Shell;

namespace Lunar.Desktop.Features.Settings;

/// <summary>
/// The soft black and white of Lunar's ordinary windows (2026-11-18, the owner's request): charcoal or paper grey, never near-black with pure
/// white, with the soft controls that go with them (ADR-0048). Which of the two palettes follows the theme the rest of Lunar uses, read from the app's background colour; High Contrast keeps Windows' colours.
/// </summary>
internal sealed class SoftPalette(Window window)
{
    private ResourceDictionary? _soft;
    private bool _hasControls;

    /// <summary>Paints the title bar in the colour of the window; null leaves it to Windows.</summary>
    internal IWindowFrame? Frame { get; set; }

    /// <summary>The palette in use ("Dark" or "Light"), or null in High Contrast or before the first <see cref="Apply"/>.</summary>
    internal string? Name { get; private set; }

    /// <summary>Chooses again; call it after every settings change, because the theme may just have changed.</summary>
    internal void Apply()
    {
        UpdatePalette();
        if (Frame is null)
            return;
        var color = Name is not null && window.TryFindResource("Lunar.Color.Background") is Color c ? (c.R << 16) | (c.G << 8) | c.B : (int?)null;
        Frame.Paint(new System.Windows.Interop.WindowInteropHelper(window).Handle, Name == "Dark", color);
    }

    private void UpdatePalette()
    {
        // The controls once, below the palette, which has the last word about colours. High Contrast uses them too, with a line around each.
        if (!_hasControls && Load("SoftControls") is { } controls)
        {
            _hasControls = true;
            window.Resources.MergedDictionaries.Add(controls);
        }

        var dark = System.Windows.Application.Current?.TryFindResource("Lunar.Color.Background") is not Color background || Luminance(background) < 0.5;
        var name = SystemParameters.HighContrast ? null : dark ? "Dark" : "Light";
        if (_soft is not null && Name == name)
            return; // already there; a slider saves many times while it moves
        if (_soft is not null)
        {
            window.Resources.MergedDictionaries.Remove(_soft);
            _soft = null;
            Name = null;
        }

        if (name is null)
            return;
        _soft = Load("Colors.Settings." + name);
        if (_soft is null)
            return; // without its palette the window keeps the Lunar one

        window.Resources.MergedDictionaries.Add(_soft);
        Name = name;
    }

    private static ResourceDictionary? Load(string file)
    {
        try
        {
            return new ResourceDictionary { Source = new Uri($"/Lunar.Desktop;component/Themes/{file}.xaml", UriKind.Relative) };
        }
        catch (Exception ex) when (ex is System.IO.IOException or InvalidOperationException or System.Windows.Markup.XamlParseException)
        {
            return null;
        }
    }

    private static double Luminance(Color c) => ((0.2126 * c.R) + (0.7152 * c.G) + (0.0722 * c.B)) / 255.0;
}
