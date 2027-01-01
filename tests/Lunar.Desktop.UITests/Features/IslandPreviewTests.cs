using System.Windows;
using System.Windows.Automation.Peers;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Lunar.Application.Settings;
using Lunar.Application.Settings.Models;
using Lunar.Desktop.Features.Eyes;
using Lunar.Desktop.Features.Settings;
using Lunar.Desktop.Shell;
using Lunar.Desktop.UITests.Shell;
using Xunit;

namespace Lunar.Desktop.UITests.Features;

// FE-69: the live picture of the island in Settings.
public sealed class IslandPreviewTests
{
    private static void With(AppearanceSettings look, Action<IslandPreview, SettingsService, Window> check) => IslandLookTests.RunOnSta(() =>
    {
        var repository = new SettingsWindowTests.Repository();
        repository.Stored = repository.Stored with { Appearance = look };
        using var service = new SettingsService(repository);
        service.LoadAsync(CancellationToken.None).GetAwaiter().GetResult();
        using var model = new SettingsViewModel(service, new SettingsWindowTests.Environment(), new SettingsWindowTests.Folders(), work => work(), false, null);
        var preview = new IslandPreview { DataContext = model };
        var window = new Window { Content = preview, Width = 800, Height = 220, Left = -20000, Top = -20000, ShowActivated = false, ShowInTaskbar = false, WindowStyle = WindowStyle.None };
        window.Show();
        window.UpdateLayout();
        try
        {
            check(preview, service, window);
        }
        finally
        {
            window.Close();
        }
    });

    private static void Save(SettingsService service, Func<AppearanceSettings, AppearanceSettings> change) =>
        Assert.True(service.UpdateAsync(s => s with { Appearance = change(s.Appearance) }, CancellationToken.None).GetAwaiter().GetResult().IsSuccess);

    private static byte[] Pixels(Visual visual, double width, double height)
    {
        var bitmap = new RenderTargetBitmap((int)width, (int)height, 96, 96, PixelFormats.Pbgra32);
        var at = new DrawingVisual(); // wherever it stands in its parent
        using (var draw = at.RenderOpen())
            draw.DrawRectangle(new VisualBrush(visual) { Stretch = Stretch.None, ViewboxUnits = BrushMappingMode.Absolute, Viewbox = new Rect((Point)VisualTreeHelper.GetOffset(visual), new Size((int)width, (int)height)) }, null, new Rect(0, 0, (int)width, (int)height));
        bitmap.Render(at);
        var pixels = new byte[(int)width * (int)height * 4];
        bitmap.CopyPixels(pixels, (int)width * 4, 0);
        return pixels;
    }

    [Theory]
    [InlineData(IslandStyle.Pill, EyesVisibility.WhileClosed)]
    [InlineData(IslandStyle.Notch, EyesVisibility.WhileClosed)]
    [InlineData(IslandStyle.Pill, EyesVisibility.Never)]
    public void TheClosedIslandInThePictureIsDrawnLikeTheRealOne(IslandStyle style, EyesVisibility eyes) => With(new AppearanceSettings { IslandStyle = style, Eyes = eyes, ReduceMotion = true }, (preview, _, _) =>
    {
        using var rig = new IslandLookTests.Rig();
        rig.UseStyle(style);
        rig.Shell.SetEyes(eyes);
        rig.Rest();
        var real = rig.PillBorder;
        var picture = Assert.IsType<Border>(preview.Closed);
        Assert.Equal(real.ActualWidth, picture.ActualWidth, 0.9); // whole pixels of the screen's scale
        Assert.Equal(real.ActualHeight, picture.ActualHeight, 0.9);
        var a = Pixels(real, real.ActualWidth, real.ActualHeight);
        var b = Pixels(picture, real.ActualWidth, real.ActualHeight);
        var different = a.Zip(b).Count(p => Math.Abs(p.First - p.Second) > 24);
        if (System.Environment.GetEnvironmentVariable("LUNAR_RENDER_DIR") is { Length: > 0 } dir)
        {
            Save(a, System.IO.Path.Combine(dir, $"{style}-{eyes}-real.png"));
            Save(b, System.IO.Path.Combine(dir, $"{style}-{eyes}-picture.png"));
        }

        void Save(byte[] pixels, string path)
        {
            var encoder = new PngBitmapEncoder();
            encoder.Frames.Add(BitmapFrame.Create(BitmapSource.Create((int)real.ActualWidth, (int)real.ActualHeight, 96, 96, PixelFormats.Pbgra32, null, pixels, (int)real.ActualWidth * 4)));
            using var file = System.IO.File.Create(path);
            encoder.Save(file);
        }

        // A fraction of a pixel at the edges is allowed; a line or an eye that is missing is at least twice that.
        Assert.True(different < a.Length / 50, $"{different} of {a.Length} values differ.");
    });

    [Fact]
    public void TheOpenIslandHasTheColourOfTheMusicAsTheRealOneDoes() => With(new AppearanceSettings { ReduceMotion = true }, (preview, service, _) =>
    {
        using var rig = new IslandLookTests.Rig();
        rig.Window.SetMusic(IslandPreview.SampleColor);
        rig.Open(true);
        Assert.Equal(((IslandGlow)rig.Window.FindName("Glow")).Bottom, preview.Glow!.Bottom);
        Assert.Equal(((SolidColorBrush)rig.Window.FindResource("Lunar.Brush.Control")).Color, ((SolidColorBrush)preview.Open!.FindResource("Lunar.Brush.Control")).Color);

        Save(service, a => a with { MusicColors = false });
        Assert.Equal(Colors.Black, preview.Glow!.Bottom);
        Assert.NotEqual(((SolidColorBrush)rig.Window.FindResource("Lunar.Brush.Control")).Color, ((SolidColorBrush)preview.Open!.FindResource("Lunar.Brush.Control")).Color);
    });

    [Theory]
    [InlineData(IslandStyle.Pill)]
    [InlineData(IslandStyle.Notch)]
    public void GlassIsShownAsGlassAndFollowsTheSlider(IslandStyle style) => With(new AppearanceSettings { ReduceMotion = true, IslandStyle = style }, (preview, service, window) =>
    {
        Assert.Empty(Descendants<IslandGlass>(preview));
        Save(service, a => a with { IslandSurface = IslandSurface.Glass, IslandTransparency = 90 });
        window.UpdateLayout();
        var panes = Descendants<IslandGlass>(preview).ToList();
        Assert.Equal(2, panes.Count);
        Assert.All(panes, p => Assert.True(p.HasPicture && p.IsVisible));
        Assert.True(preview.Glow!.IsGlass);
        var clear = panes[0].Numbers.Tint.W;
        if (System.Environment.GetEnvironmentVariable("LUNAR_RENDER_DIR") is { Length: > 0 } dir)
        {
            var encoder = new PngBitmapEncoder();
            var pixels = Pixels(preview, 780, 128);
            encoder.Frames.Add(BitmapFrame.Create(BitmapSource.Create(780, 128, 96, 96, PixelFormats.Pbgra32, null, pixels, 780 * 4)));
            using var file = System.IO.File.Create(System.IO.Path.Combine(dir, $"glass-{style}.png"));
            encoder.Save(file);
        }

        Save(service, a => a with { IslandTransparency = 10 });
        Assert.Same(panes[0], Descendants<IslandGlass>(preview).First()); // the same picture, only more solid
        Assert.True(panes[0].Numbers.Tint.W > clear);
        Save(service, a => a with { IslandSurface = IslandSurface.Black });
        Assert.Empty(Descendants<IslandGlass>(preview));
    });

    [Fact]
    public void EveryChoiceIsSeenAtOnce() => With(new AppearanceSettings { ReduceMotion = true }, (preview, service, window) =>
    {
        EyesArt[] Shown()
        {
            window.UpdateLayout();
            return [.. Descendants<EyesView>(preview).Select(e => e.Shown)];
        }

        Assert.Equal([EyesArt.Eyes, EyesArt.Line], Shown());
        Save(service, a => a with { Eyes = EyesVisibility.Always });
        Assert.Equal([EyesArt.Eyes, EyesArt.Eyes], Shown());
        Save(service, a => a with { Eyes = EyesVisibility.Never });
        Assert.Equal([EyesArt.Nothing, EyesArt.Line], Shown());
        Assert.Equal(IslandLayout.IdleHeight, preview.Closed!.Height);
        Save(service, a => a with { IslandStyle = IslandStyle.Notch });
        Assert.Equal(IslandLayout.NotchIdleHeight, preview.Closed!.Height);
        Assert.Equal(new Thickness(0), preview.Closed.BorderThickness);
    });

    [Fact]
    public void ItCostsNothingWhileItIsNotSeen() => With(new AppearanceSettings(), (preview, service, window) =>
    {
        Assert.Equal(SystemParameters.ClientAreaAnimation, preview.IsAlive); // the eyes blink
        preview.Visibility = Visibility.Collapsed; // another category
        Assert.False(preview.IsAlive);
        Assert.Empty(preview.Children);
        Save(service, a => a with { IslandStyle = IslandStyle.Notch });
        Assert.Empty(preview.Children);

        preview.Visibility = Visibility.Visible;
        Assert.Equal(IslandLayout.NotchIdleHeight, preview.Closed!.Height);
        Assert.Equal(SystemParameters.ClientAreaAnimation, preview.IsAlive);
        window.Close();
        Assert.Empty(preview.Children);
        Assert.False(preview.IsAlive);
    });

    [Theory]
    [InlineData(true, true)]
    [InlineData(false, false)]
    public void TheEyesStandStillWhereTheyDoInTheIsland(bool reduce, bool eyesMove) =>
        With(new AppearanceSettings { ReduceMotion = reduce, EyeAnimationEnabled = eyesMove }, (preview, _, _) => Assert.False(preview.IsAlive));

    [Fact]
    public void AScreenReaderPassesOverIt() => With(new AppearanceSettings(), (preview, _, _) =>
    {
        var peer = UIElementAutomationPeer.CreatePeerForElement(preview);
        Assert.False(peer.IsControlElement());
        Assert.True(peer.GetChildren() is null or { Count: 0 });
    });

    private static IEnumerable<T> Descendants<T>(DependencyObject root)
        where T : DependencyObject
    {
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
        {
            var child = VisualTreeHelper.GetChild(root, i);
            if (child is T match)
                yield return match;
            foreach (var nested in Descendants<T>(child))
                yield return nested;
        }
    }
}
