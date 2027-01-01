using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Lunar.Desktop.Controls;
using Xunit;
using Look = Lunar.Desktop.UITests.Shell.IslandLookTests;

namespace Lunar.Desktop.UITests.Controls;

// FE-66, ADR-0048: how each state of a control in Settings looks, read from the pixels.
public sealed class SoftFaceTests
{
    private static readonly Color Fill = Color.FromRgb(50, 50, 50), Hot = Color.FromRgb(70, 70, 70), Down = Color.FromRgb(40, 40, 40), On = Color.FromRgb(0, 0, 250);
    private static readonly Color Line = Color.FromRgb(250, 0, 0), Ring = Color.FromRgb(0, 250, 0), Knob = Color.FromRgb(200, 200, 200), OnKnob = Color.FromRgb(250, 250, 250);

    private static SoftFace Face() => new()
    {
        Width = 60,
        Height = 26,
        Margin = new Thickness(10),
        Fill = new SolidColorBrush(Fill),
        HotFill = new SolidColorBrush(Hot),
        PressedFill = new SolidColorBrush(Down),
        OnFill = new SolidColorBrush(On),
        Line = new SolidColorBrush(Line),
        Ring = new SolidColorBrush(Ring)
    };

    /// <summary>The colour at a place of the face; its own corner is 0, 0.</summary>
    private static Color At(SoftFace face, double x, double y)
    {
        var room = new System.Windows.Controls.Border { Child = face, Background = Brushes.Black };
        room.Measure(new Size(80, 46));
        room.Arrange(new Rect(0, 0, 80, 46));
        room.UpdateLayout();
        var bitmap = new RenderTargetBitmap(80, 46, 96, 96, PixelFormats.Pbgra32);
        bitmap.Render(room);
        room.Child = null;
        var pixel = new byte[4];
        bitmap.CopyPixels(new Int32Rect((int)(x + 10), (int)(y + 10), 1, 1), pixel, 4, 0);
        return Color.FromRgb(pixel[2], pixel[1], pixel[0]);
    }

    private static Color Middle(SoftFace face) => At(face, 30, 13);

    private static Color Edge(SoftFace face) => At(face, 30, 0);

    // On a scaled display the line is one device pixel, which is a little less than one pixel of this picture.
    private static void AssertLined(SoftFace face)
    {
        var edge = Edge(face);
        Assert.True(edge is { R: > 200, G: < 20 }, edge.ToString(System.Globalization.CultureInfo.InvariantCulture));
    }

    private static Color Outside(SoftFace face) => At(face, 30, -3);

    [Fact]
    public void AtRestThereIsOnlyASoftFill() => Look.RunOnSta(() =>
    {
        Assert.Equal(Fill, Middle(Face()));
        Assert.Equal(Fill, Edge(Face()));
        Assert.Equal(Colors.Black, Outside(Face()));
    });

    [Fact]
    public void ThePointerBringsALineAndAPressDarkensTheFill() => Look.RunOnSta(() =>
    {
        var face = Face();
        face.IsHot = true;
        Assert.Equal(Hot, Middle(face));
        AssertLined(face);
        face.IsPressed = true;
        Assert.Equal(Down, Middle(face));
        face.IsPressed = face.IsHot = false;
        Assert.Equal(Fill, Middle(face));
        Assert.Equal(Fill, Edge(face));
    });

    [Fact]
    public void TheKeyboardHasARingOutsideWithAGap() => Look.RunOnSta(() =>
    {
        var face = Face();
        face.HasFocus = true;
        Assert.True(face.IsRinged);
        Assert.Equal(Ring, Outside(face));
        Assert.Equal(Colors.Black, At(face, 30, -1));
        face.HasFocus = false;
        Assert.Equal(Colors.Black, Outside(face));
    });

    [Fact]
    public void OnIsTheAccentAlsoUnderThePointer() => Look.RunOnSta(() =>
    {
        var face = Face();
        face.IsOn = true;
        Assert.Equal(On, Middle(face));
        face.IsHot = face.IsPressed = true;
        Assert.Equal(On, Middle(face));
        AssertLined(face);
    });

    [Fact]
    public void TheKnobOfASwitchGoesToTheOtherSide() => Look.RunOnSta(() =>
    {
        var face = Face();
        face.Radius = 13;
        face.Knob = new SolidColorBrush(Knob);
        face.OnKnob = new SolidColorBrush(OnKnob);
        Assert.Equal((Knob, Fill), (At(face, 13, 13), At(face, 47, 13)));
        face.IsOn = true;
        Assert.Equal((On, OnKnob), (At(face, 13, 13), At(face, 47, 13)));
    });

    [Fact]
    public void HighContrastKeepsTheLineAtRest() => Look.RunOnSta(() =>
    {
        var face = Face();
        face.AlwaysLined = true;
        AssertLined(face);
        Assert.Equal(Fill, Middle(face));
    });
}
