using System.Windows;
using System.Windows.Media;

namespace Lunar.Desktop.Features.Settings;

/// <summary>
/// The soft black and white of Lunar's ordinary windows (2026-11-18, the owner's request): charcoal or paper grey, never near-black with pure
/// white, with the soft controls that go with them (ADR-0048). Which of the two palettes follows the theme the rest of Lunar uses, read from the app's background colour; High Contrast keeps Windows' colours.
/// </summary>
internal sealed class SoftPalette(Window window)
{
    private ResourceDictionary? _soft;
    private bool _hasControls;

    /// <summary>The palette in use ("Dark" or "Light"), or null in High Contrast or before the first <see cref="Apply"/>.</summary>
    internal string? Name { get; private set; }

    /// <summary>Chooses again; call it after every settings change, because the theme may just have changed.</summary>
    internal void Apply()
    {
        // The controls once, below the palette, which has the last word about colours. High Contrast uses them too, with a line around each.
        if (!_hasControls && Load("SoftControls") is { } controls)
        {
            _hasControls = true;
            window.Resources.MergedDictionaries.Add(controls);
        }

        if (_soft is not null)
        {
            window.Resources.MergedDictionaries.Remove(_soft);
            _soft = null;
            Name = null;
        }

        if (SystemParameters.HighContrast)
            return;
        var dark = System.Windows.Application.Current?.TryFindResource("Lunar.Color.Background") is not Color background || Luminance(background) < 0.5;
        var name = dark ? "Dark" : "Light";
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
