using System.Windows;

namespace Lunar.Desktop.Themes;

/// <summary>The island's own colours (ADR-0033 §2) and the brushes that use them, as new dictionaries. Not for High Contrast.</summary>
internal static class IslandPalette
{
    internal static IReadOnlyList<ResourceDictionary> Load() => [Of(ThemeApplier.Dark), Of(ThemeApplier.Island), Of("Components.xaml")];

    /// <summary>What lies over it while the island is glass (FE-78).</summary>
    internal static ResourceDictionary Glass() => Of(ThemeApplier.IslandGlass);

    private static ResourceDictionary Of(string file) => new() { Source = new Uri("/Lunar.Desktop;component/Themes/" + file, UriKind.Relative) };
}
