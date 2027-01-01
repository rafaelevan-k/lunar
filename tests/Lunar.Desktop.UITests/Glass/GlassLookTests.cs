using System.Windows.Media;
using Lunar.Desktop.Glass;
using Xunit;

namespace Lunar.Desktop.UITests.Glass;

public sealed class GlassLookTests
{
    /// <summary>The ground and the text of the dark and the light palette; ThemeContrastTests keeps those themselves.</summary>
    [Theory]
    [InlineData("Dark")]
    [InlineData("Light")]
    public void TextOnThePlateCanBeReadOverAnythingAtEveryTransparency(string theme)
    {
        var palette = System.Xml.Linq.XDocument.Load(Path.Combine(Themes.ThemeTokenTests.DesktopDirectory, "Themes", $"Colors.{theme}.xaml"));
        var ground = Of(palette, "Lunar.Color.Background");
        var text = Of(palette, "Lunar.Color.TextPrimary");
        for (var transparency = 0; transparency <= 100; transparency++)
        {
            foreach (var behind in new[] { Colors.Black, Colors.White, Colors.Gray, Colors.Red, Colors.Yellow, Colors.Blue })
            {
                var glass = Mix(behind, ground, GlassLook.Tint(transparency));
                var plate = Mix(glass, ground, GlassLook.Plate(transparency));
                Assert.True(Contrast(plate, text) >= 4.5, $"{theme} {transparency} over {behind}: {Contrast(plate, text):0.00}");
            }
        }
    }

    [Fact]
    public void ClearerGlassIsLessTintedAndLessSoft()
    {
        Assert.True(GlassLook.Tint(0) > 0.9);
        Assert.True(GlassLook.Tint(100) is > 0 and < 0.1);
        Assert.True(GlassLook.Blur(0) > GlassLook.Blur(100));
        Assert.Equal(0, GlassLook.Plate(0));
    }

    private static Color Of(System.Xml.Linq.XDocument palette, string key) => (Color)ColorConverter.ConvertFromString(
        palette.Descendants().Single(e => e.Attributes().Any(a => a.Name.LocalName == "Key" && a.Value == key)).Value);

    private static Color Mix(Color below, Color above, double alpha) => Color.FromRgb(Blend(below.R, above.R, alpha), Blend(below.G, above.G, alpha), Blend(below.B, above.B, alpha));

    private static byte Blend(byte below, byte above, double alpha) => (byte)Math.Round((below * (1 - alpha)) + (above * alpha));

    private static double Contrast(Color a, Color b)
    {
        var (x, y) = (Luminance(a), Luminance(b));
        return (Math.Max(x, y) + 0.05) / (Math.Min(x, y) + 0.05);
    }

    private static double Luminance(Color c) => (0.2126 * Linear(c.R)) + (0.7152 * Linear(c.G)) + (0.0722 * Linear(c.B));

    private static double Linear(byte value) => value / 255.0 is var v && v <= 0.04045 ? v / 12.92 : Math.Pow((v + 0.055) / 1.055, 2.4);
}
