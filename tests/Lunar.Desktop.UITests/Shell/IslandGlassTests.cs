using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Media.Media3D;
using Lunar.Application.Settings.Models;
using Lunar.Desktop.Glass;
using Lunar.Desktop.Shell;
using Lunar.Desktop.UITests.Features;
using Lunar.Desktop.UITests.Glass;
using Lunar.Windows.Capture;
using Xunit;
using static Lunar.Desktop.UITests.Shell.IslandLookTests;

namespace Lunar.Desktop.UITests.Shell;

/// <summary>The Pill and the Notch made of glass (FE-78, ADR-0049).</summary>
public sealed class IslandGlassTests
{
    private const int White = 0xFFFFFF;

    private static IslandGlass Pane(Rig rig) => Assert.IsType<IslandGlass>(rig.Window.FindName("Pane"));

    private static (Rig Rig, DockRig.FakeBackdrop Screen) Glass(int transparency = 60, bool reduceMotion = true, int fill = White)
    {
        var screen = new DockRig.FakeBackdrop { Fill = fill };
        var rig = new Rig(reduceMotion: reduceMotion, backdrop: screen);
        rig.Window.SetSurface(glass: true, transparency);
        DockRig.Until(() => rig.Window.ShowsGlass);
        rig.Settle();
        return (rig, screen);
    }

    [Fact]
    public void TheIslandIsBlackUntilThereIsAPictureAndAgainWhenItIsSolid() => RunOnSta(() =>
    {
        var screen = new DockRig.FakeBackdrop();
        using var rig = new Rig(backdrop: screen);
        Assert.Empty(screen.Watches); // black costs nothing
        rig.Window.SetSurface(glass: true, 60);
        Assert.False(rig.Window.ShowsGlass);
        Assert.Equal(Colors.Black, ((SolidColorBrush)rig.PillBorder.Background).Color);
        DockRig.Until(() => rig.Window.ShowsGlass);
        Assert.Equal(Colors.Transparent, ((SolidColorBrush)rig.PillBorder.Background).Color);
        Assert.Equal(Visibility.Visible, Pane(rig).Visibility);

        rig.Window.SetSurface(glass: false, 60); // the setting, High Contrast, or Windows without transparency
        Assert.False(rig.Window.ShowsGlass);
        Assert.True(Assert.Single(screen.Watches).IsDisposed);
        Assert.Equal(Colors.Black, ((SolidColorBrush)rig.PillBorder.Background).Color);
        Assert.Equal(Visibility.Collapsed, Pane(rig).Visibility);
        Assert.Equal((Color)ColorConverter.ConvertFromString("#181A22"), ((SolidColorBrush)rig.Window.FindResource("Lunar.Brush.Surface")).Color);
    });

    [Fact]
    public void NothingIsReadWhileTheIslandIsHidden() => RunOnSta(() =>
    {
        var (rig, screen) = Glass();
        using (rig)
        {
            var watch = Assert.Single(screen.Watches);
            Assert.NotNull(watch.Area);
            rig.Window.Hide();
            Assert.Null(watch.Area);
            rig.Window.Show();
            Assert.NotNull(watch.Area);
        }

        Assert.True(screen.Watches[0].IsDisposed);
    });

    [Theory]
    [InlineData(IslandStyle.Pill)]
    [InlineData(IslandStyle.Notch)]
    public void TheGlassHasTheOutlineOfTheIslandInEveryFrameWithoutALayout(IslandStyle style) => RunOnSta(() =>
    {
        var (rig, screen) = Glass(reduceMotion: false);
        using (rig)
        {
            rig.UseStyle(style);
            Check();
            var closed = screen.Watches[0].Area!;
            rig.Island.Toggle();
            var layouts = 0;
            rig.Settle();
            Pane(rig).SizeChanged += (_, _) => layouts++;
            while (rig.Window.IsMoving)
            {
                rig.Window.Advance(1.0 / 60);
                if (rig.Window.IsMoving)
                    Check();
            }

            Assert.Equal(0, layouts);
            rig.Settle();
            Check();
            Assert.True(screen.Watches[0].Area!.Height > closed.Height * 3); // what is behind the whole panel
            rig.Island.Collapse();
            rig.Rest();
            Check();
            Assert.Equal(closed, screen.Watches[0].Area);
        }

        void Check()
        {
            var numbers = Pane(rig).Numbers;
            var outline = rig.Window.OutlineSize;
            Assert.Equal(outline.Width, numbers.Shape.X, 0.01);
            Assert.Equal(rig.Window.ActualWidth / 2, numbers.Place.Z, 0.6);
            var lower = numbers.Place.W + (numbers.Shape.Y / 2);
            Assert.Equal(outline.Height, lower, 0.01);
            if (style == IslandStyle.Notch)
                Assert.True(numbers.Place.W - (numbers.Shape.Y / 2) < -numbers.Shape.Z); // its upper corners are above the screen
            else
                Assert.Equal(0, numbers.Place.W - (numbers.Shape.Y / 2), 0.01);
        }
    });

    [Theory]
    [InlineData(0)]
    [InlineData(60)]
    [InlineData(100)]
    public void WhiteBehindTheGlassIsDimmedWhereTextIsAndBlackStaysBlack(int transparency) => RunOnSta(() =>
    {
        foreach (var (fill, low, high) in new[] { (White, transparency == 0 ? 0 : GlassLook.Dimmed(0.2), GlassLook.Brightest), (0, 0, 0.01) })
        {
            var (rig, _) = Glass(transparency, fill: fill);
            using (rig)
            {
                var pane = Pane(rig);
                var picture = new RenderTargetBitmap((int)pane.ActualWidth, (int)pane.ActualHeight, 96, 96, PixelFormats.Pbgra32);
                picture.Render(pane);
                var pixel = new byte[4];
                picture.CopyPixels(new Int32Rect(picture.PixelWidth / 2, picture.PixelHeight / 2, 1, 1), pixel, 4, 0);
                Assert.Equal(255, pixel[3]);
                Assert.InRange(pixel.Take(3).Max() / 255.0, low, high + 0.005);
                picture.CopyPixels(new Int32Rect(1, 1, 1, 1), pixel, 4, 0);
                Assert.Equal(0, pixel[3]); // nothing beside the pill
            }
        }
    });

    [Fact]
    public void EveryTextAndSymbolKeepsItsContrastOnTheBrightestGlass()
    {
        var palette = System.Xml.Linq.XDocument.Load(Path.Combine(Themes.ThemeTokenTests.DesktopDirectory, "Themes", "Colors.IslandGlass.xaml"));
        Color Of(string key) => (Color)ColorConverter.ConvertFromString(palette.Descendants().Single(e => e.Attributes().Any(a => a.Value == "Lunar.Brush." + key)).Attribute("Color")!.Value);
        Assert.Equal(GlassLook.Brightest, GlassLook.Dimmed(1), 0.0001);
        for (var bright = 0.0; bright <= 1; bright += 0.01)
            Assert.True(GlassLook.Dimmed(bright) <= GlassLook.Brightest + 0.0001);
        foreach (var surface in new[] { "", "Surface", "Control", "ControlHover" })
        {
            var veil = surface.Length == 0 ? 0 : Of(surface).A / 255.0;
            var ground = Linear(GlassLook.Brightest + (veil * (1 - GlassLook.Brightest)));
            foreach (var (text, needed) in new[] { ("TextPrimary", 4.5), ("TextSecondary", 4.5), ("Error", 4.5), ("Success", 4.5), ("TextDisabled", 3), ("Recording", 3) })
            {
                var color = text == "TextPrimary" ? (Color)ColorConverter.ConvertFromString("#F6F7FB") : Of(text);
                var ratio = ((0.2126 * Linear(color.R / 255.0)) + (0.7152 * Linear(color.G / 255.0)) + (0.0722 * Linear(color.B / 255.0)) + 0.05) / (ground + 0.05);
                Assert.True(ratio >= needed, $"{text} on {surface}: {ratio:0.00}");
            }
        }

        static double Linear(double v) => v <= 0.04045 ? v / 12.92 : Math.Pow((v + 0.055) / 1.055, 2.4);
    }

    [Theory]
    [InlineData(IslandStyle.Pill)]
    [InlineData(IslandStyle.Notch)]
    public void NoTextOfAnyPageOrCardIsAtTheBrightEdge(IslandStyle style) => RunOnSta(() =>
    {
        var (rig, _) = Glass();
        using (rig)
        {
            rig.UseStyle(style);
            rig.Play(Song(Color.FromRgb(200, 60, 120)));
            rig.Rest();
            Check("closed with music");
            rig.Open(true);
            for (var page = 0; page < rig.Pages.Count; page++)
            {
                rig.Navigation.GoTo(page);
                rig.Settle();
                Check(rig.Navigation.Titles[page]);
            }

            rig.Open(false);
            rig.Clicks.Open(IslandActivity.MediaPlaying);
            rig.Rest();
            Check("card");
        }

        void Check(string what)
        {
            var edge = style == IslandStyle.Notch ? new Rect(rig.Window.OutlineSize) { Y = -20, Height = rig.Window.OutlineSize.Height + 20 } : new Rect(rig.Window.OutlineSize);
            edge.Inflate(-5, -5); // the glass is as dark as it gets from there on
            foreach (var text in Descendants(rig.PillBorder).OfType<TextBlock>().Where(t => t.IsVisible && t.Text.Length > 0 && t.ActualWidth > 0))
            {
                var place = text.TransformToAncestor(rig.PillBorder).TransformBounds(new Rect(text.RenderSize));
                var seen = Rect.Intersect(place, new Rect(rig.Window.OutlineSize));
                if (seen.IsEmpty || seen.Width < 1 || seen.Height < 1 || Clipped(text))
                    continue; // on a page beside this one, or scrolled away
                Assert.True(seen.Top >= edge.Top && seen.Bottom <= edge.Bottom && seen.Left >= edge.Left && seen.Right <= edge.Right, $"{what}: '{text.Text}' at {seen} in {edge}");
            }
        }

        bool Clipped(FrameworkElement text)
        {
            for (DependencyObject? at = VisualTreeHelper.GetParent(text); at is FrameworkElement parent && parent != rig.PillBorder; at = VisualTreeHelper.GetParent(at))
            {
                if (parent.ClipToBounds || parent is ScrollViewer or ScrollContentPresenter)
                {
                    var place = text.TransformToAncestor(parent).TransformBounds(new Rect(text.RenderSize));
                    if (!new Rect(parent.RenderSize).Contains(place))
                        return true;
                }
            }

            return false;
        }
    });

    [Fact]
    public void TheColourOfTheMusicIsAVeilOverTheGlass() => RunOnSta(() =>
    {
        var (rig, _) = Glass();
        using (rig)
        {
            var glow = Assert.IsType<IslandGlow>(rig.Window.FindName("Glow"));
            rig.Window.SetMusic(Color.FromRgb(200, 60, 120));
            rig.Open(true);
            Assert.Equal(Visibility.Visible, glow.Visibility);
            Assert.Equal(IslandGlow.GlassAlpha, glow.Bottom.A);
            Assert.True(glow.Bottom.R > glow.Bottom.G);
            Assert.Equal((Color)ColorConverter.ConvertFromString("#0DFFFFFF"), ((SolidColorBrush)rig.Window.FindResource("Lunar.Brush.Surface")).Color);
            rig.Window.SetMusic(null);
            Assert.Equal(0, glow.Bottom.A);

            rig.Window.SetMusic(Color.FromRgb(200, 60, 120));
            rig.Window.SetSurface(glass: false, 60); // also while it is open
            Assert.Equal(255, glow.Bottom.A);
            Assert.NotEqual((Color)ColorConverter.ConvertFromString("#181A22"), ((SolidColorBrush)rig.Window.FindResource("Lunar.Brush.Surface")).Color);
        }
    });

    [Fact]
    public void TheLidsAndTooltipsStillHideWhatIsBelowThem() => RunOnSta(() =>
    {
        var (rig, _) = Glass();
        using (rig)
            Assert.Equal(255, ((SolidColorBrush)rig.Window.FindResource("Lunar.Brush.Cover")).Color.A);
    });

    [Fact]
    public void TheCircleOfASecondActivityIsGlassToo() => RunOnSta(() =>
    {
        var (rig, _) = Glass();
        using (rig)
        {
            rig.Play(Song(Color.FromRgb(200, 60, 120)));
            rig.RunFocus(true);
            rig.Rest();
            Assert.NotEqual(IslandActivity.Eyes, rig.SecondCircle.Activity);
            var pane = Assert.Single(Descendants(rig.SecondCircle).OfType<GlassPane>());
            Assert.True(pane.IsVisible && pane.ShowsGlass && pane.IsDimmed);
            rig.Window.SetSurface(glass: false, 60);
            Assert.False(pane.IsVisible);
            Assert.Equal(Colors.Black, ((SolidColorBrush)rig.SecondCircle.Background).Color);
        }
    });

    /// <summary>LUNAR_SHOTS=&lt;folder&gt;: the island of real glass over the real screen, over a picture, white and black.</summary>
    [Theory]
    [InlineData(IslandStyle.Pill)]
    [InlineData(IslandStyle.Notch)]
    public void OnTheRealScreen(IslandStyle style)
    {
        var folder = GlassOnScreenTests.Folder ?? "";
        if (folder.Length == 0)
            Assert.Skip("Draws on the real screen; set LUNAR_SHOTS.");
        RunOnSta(() =>
        {
            foreach (var (ground, plain) in new[] { ("picture", (Brush?)null), ("white", Brushes.White), ("black", Brushes.Black) })
            {
                using var stage = new GlassOnScreenTests.Stage(498, style == IslandStyle.Notch ? 0 : 70, 540, 390, plain);
                nint own = 0;
                using var rig = new Rig(backdrop: new ScreenBackdrop(null, other => other == own));
                var window = new WindowInteropHelper(rig.Window).Handle;
                own = window;
                GlassOnScreenTests.SetWindowDisplayAffinity(window, 0x11);
                rig.UseStyle(style);
                foreach (var transparency in ground == "picture" ? new[] { 0, 60, 100 } : [0, 100])
                {
                    rig.Window.SetSurface(glass: true, transparency);
                    Shoot("eyes");
                    rig.Play(Song(Color.FromRgb(200, 60, 120)));
                    rig.RunFocus(true);
                    rig.Rest();
                    Shoot("music-focus");
                    rig.RunFocus(false);
                    rig.Clicks.Open(IslandActivity.MediaPlaying);
                    rig.Rest();
                    Shoot("card");
                    rig.Open(false);
                    rig.Navigation.GoTo(0);
                    rig.Open(true);
                    for (var page = 0; page < rig.Pages.Count; page++)
                    {
                        rig.Navigation.GoTo(page);
                        rig.Rest();
                        Shoot($"page{page}");
                    }

                    rig.Play();
                    rig.Open(false);

                    void Shoot(string what)
                    {
                        GlassOnScreenTests.Rest(500);
                        Assert.True(rig.Window.ShowsGlass);
                        rig.Window.FreezeGlass();
                        GlassOnScreenTests.Rest(100);
                        GlassOnScreenTests.SetWindowDisplayAffinity(window, 0);
                        GlassOnScreenTests.Rest(250);
                        stage.Save(Path.Combine(folder, $"{style}-{ground}-{transparency}-{what}.png"));
                        GlassOnScreenTests.SetWindowDisplayAffinity(window, 0x11);
                        GlassOnScreenTests.Rest(100);
                        rig.Window.SetSurface(glass: true, transparency);
                    }
                }
            }
        });
    }

    private static IEnumerable<DependencyObject> Descendants(DependencyObject root)
    {
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
        {
            var child = VisualTreeHelper.GetChild(root, i);
            yield return child;
            foreach (var inner in Descendants(child))
                yield return inner;
        }
    }
}
