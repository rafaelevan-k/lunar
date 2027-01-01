using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Lunar.Application.Media.Models;
using Lunar.Application.Settings.Models;
using Lunar.Application.Shell.Models;
using Lunar.Desktop.Features.MediaControls;
using Lunar.Desktop.Shell;
using Xunit;
using static Lunar.Desktop.UITests.Shell.IslandLookTests;

namespace Lunar.Desktop.UITests.Shell;

// FE-60 (ADR-0044): the open island takes the colour of the music. How it looks on a real screen is the owner's manual check.
public sealed class MusicColorTests
{
    private static readonly Color Blue = Color.FromRgb(40, 90, 220);
    private static readonly Color Red = Color.FromRgb(210, 50, 40);
    private static readonly Color Secondary = Color.FromRgb(0xA8, 0xAD, 0xBE);
    private static readonly string[] Surfaces = ["Surface", "Control", "ControlHover"];

    private static IslandGlow Glow(Rig rig) => Assert.IsType<IslandGlow>(rig.Window.FindName("Glow"));

    private static Color Surface(Rig rig, string name) => Assert.IsType<SolidColorBrush>(rig.Pages[0].FindResource("Lunar.Brush." + name)).Color;

    private static Color Plain(Rig rig, string name) => Assert.IsType<Color>(rig.Window.FindResource("Lunar.Color." + name));

    private static MediaSessionSnapshot PausedSong(Color artwork) => new("a", "Player", "Midnight City", "M83", MediaPlaybackStatus.Paused,
        TimeSpan.FromSeconds(74), TimeSpan.FromSeconds(243), new MediaCapabilities(true, true, true, true), true, Song(artwork).Artwork);

    private static void AssertSeen(Rig rig, Color tint)
    {
        Assert.Equal(Visibility.Visible, Glow(rig).Visibility);
        Assert.Equal(1, Glow(rig).Grown);
        Assert.Equal(ArtworkTint.Deepen(tint), Glow(rig).Bottom);
        Assert.All(Surfaces, name => Assert.NotEqual(Plain(rig, name), Surface(rig, name)));
    }

    private static void AssertBlack(Rig rig)
    {
        Assert.Equal(Visibility.Collapsed, Glow(rig).Visibility);
        Assert.All(Surfaces, name => Assert.Equal(Plain(rig, name), Surface(rig, name)));
    }

    // ---- colours ------------------------------------------------------------------------------------------------------

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(60)]
    [InlineData(128)]
    [InlineData(200)]
    [InlineData(255)]
    public void TextStaysReadableOnEveryColour(int red)
    {
        for (var green = 0; green <= 255; green += 15)
        {
            for (var blue = 0; blue <= 255; blue += 15)
            {
                var tint = Color.FromRgb((byte)red, (byte)green, (byte)blue);
                var deep = ArtworkTint.Deepen(tint);
                Assert.True(ArtworkTint.Contrast(Secondary, deep) >= 4.5, $"{tint} became {deep}");
                foreach (var surface in new[] { (Color.FromRgb(0x18, 0x1A, 0x22), 0.032), (Color.FromRgb(0x36, 0x39, 0x42), 0.049) })
                {
                    var tinted = ArtworkTint.TintSurface(surface.Item1, tint, surface.Item2);
                    Assert.True(ArtworkTint.Contrast(Secondary, tinted) >= 4.5, $"{tint} gave the surface {tinted}");
                    Assert.True(ArtworkTint.Contrast(tinted, deep) >= 1.1, $"{tinted} cannot be seen on {deep}");
                }
            }
        }
    }

    [Theory]
    [InlineData(40, 90, 220)]
    [InlineData(250, 200, 190)] // pale
    [InlineData(51, 10, 10)] // dark
    [InlineData(255, 255, 0)]
    public void TheColourKeepsItsHueAndStillLooksColoured(int red, int green, int blue)
    {
        var deep = ArtworkTint.Deepen(Color.FromRgb((byte)red, (byte)green, (byte)blue));
        int[] before = [red, green, blue];
        int[] after = [deep.R, deep.G, deep.B];
        Assert.Equal(Array.IndexOf(before, before.Max()), Array.IndexOf(after, after.Max()));
        Assert.Equal(Array.IndexOf(before, before.Min()), Array.IndexOf(after, after.Min()));
        Assert.True(after.Max() - after.Min() >= 0.45 * after.Max(), $"{deep} looks grey");
        Assert.InRange(ArtworkTint.Contrast(deep, Colors.Black), 1.35, 1.55); // equally bright for every picture
    }

    [Fact]
    public void GreyAndBlackGetNoColourOfTheirOwn()
    {
        var grey = ArtworkTint.Deepen(Color.FromRgb(128, 128, 128));
        Assert.Equal((grey.R, grey.R), (grey.G, grey.B));
        Assert.Equal(Colors.Black, ArtworkTint.Deepen(Colors.Black));
    }

    // ---- when it is seen ----------------------------------------------------------------------------------------------

    [Theory]
    [InlineData(IslandStyle.Pill)]
    [InlineData(IslandStyle.Notch)]
    public void OnlyTheOpenIslandTakesTheColourOnEveryPage(IslandStyle style) => RunOnSta(() =>
    {
        using var rig = new Rig();
        rig.UseStyle(style);
        rig.Play(Song(Blue));
        AssertBlack(rig);

        rig.Open(true);
        for (var page = 0; page < rig.Pages.Count; page++)
        {
            rig.Navigation.GoTo(page);
            rig.Settle();
            AssertSeen(rig, Blue);
        }

        Assert.False(Glow(rig).IsHitTestVisible);
        rig.Open(false);
        AssertBlack(rig);
    });

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void TheCardTakesItAlsoWhileTheFocusTimerHasThePill(bool focus) => RunOnSta(() =>
    {
        using var rig = new Rig();
        rig.Play(Song(Blue));
        if (focus)
            rig.RunFocus(true);
        var activity = focus ? IslandActivity.FocusCountdown : IslandActivity.MediaPlaying;
        Assert.Equal(activity, rig.Activity.Current);

        rig.Clicks.Open(activity);
        Pump(() => rig.Island.State == IslandVisualState.Expanded);
        rig.Settle();

        Assert.NotNull(rig.Shell.ShownCard);
        AssertSeen(rig, Blue);
    });

    [Fact]
    public void WithoutMusicOrWithAGreyPictureItStaysBlack() => RunOnSta(() =>
    {
        using var rig = new Rig();
        rig.Open(true);
        AssertBlack(rig);

        rig.Play(Song(Color.FromRgb(120, 120, 120)));
        AssertBlack(rig);

        rig.Play(Song(Blue));
        Pump(() => rig.MediaView.Tint is not null);
        AssertSeen(rig, Blue);

        rig.Play();
        AssertBlack(rig);
    });

    [Fact]
    public void ThreeSecondsAfterAPauseItGoesBlack() => RunOnSta(() =>
    {
        using var rig = new Rig();
        rig.Play(Song(Blue));
        rig.Open(true);

        rig.Play(PausedSong(Blue));
        Pump(() => rig.Timer.Pending is not null);
        AssertSeen(rig, Blue);

        rig.Timer.Fire();
        rig.Settle();
        AssertBlack(rig);
    });

    [Fact]
    public void ItAlsoWorksWithTheMediaPillSwitchedOff() => RunOnSta(() =>
    {
        using var rig = new Rig();
        rig.Play(Song(Blue));
        Wait(rig.Settings.UpdateAsync(s => s with { Media = s.Media with { ShowInPill = false } }, CancellationToken.None));
        Pump(() => !rig.MediaPill.ShowsInIsland);
        rig.Open(true);
        AssertSeen(rig, Blue);

        rig.Play(PausedSong(Blue));
        Pump(() => !rig.MediaPill.IsPlaying);
        AssertBlack(rig);
    });

    [Fact]
    public void TheSwitchWorksAtOnceWhileTheIslandIsOpen() => RunOnSta(() =>
    {
        using var rig = new Rig();
        rig.Play(Song(Blue));
        rig.Open(true);
        AssertSeen(rig, Blue);

        rig.Activity.SetMusicColors(false);
        AssertBlack(rig);

        rig.Activity.SetMusicColors(true);
        AssertSeen(rig, Blue);
    });

    [Fact]
    public void WithoutTheIslandsOwnPaletteThereIsNoColour() => RunOnSta(() =>
    {
        // As in High Contrast.
        using var rig = new Rig();
        rig.Play(Song(Blue));
        rig.Open(true);
        var palette = rig.Window.IslandPalette;

        rig.Window.IslandPalette = null;
        rig.Window.ApplyPalette();
        AssertBlack(rig);

        rig.Window.IslandPalette = palette;
        rig.Window.ApplyPalette();
        AssertSeen(rig, Blue);
    });

    // ---- changes and movement -----------------------------------------------------------------------------------------

    [Fact]
    public void WithReducedMotionAnotherTrackChangesTheColourAtOnce() => RunOnSta(() =>
    {
        using var rig = new Rig();
        rig.Play(Song(Blue));
        rig.Open(true);

        rig.Window.SetMusic(Red);

        Assert.False(Glow(rig).IsFading);
        AssertSeen(rig, Red);
    });

    [Fact]
    public void AnotherTrackFadesOverAndNoMusicFadesToBlack() => RunOnSta(() =>
    {
        using var rig = new Rig(reduceMotion: false);
        rig.Play(Song(Blue));
        rig.Rest();
        rig.Island.Toggle();
        rig.Rest();
        AssertSeen(rig, Blue);

        rig.Window.SetMusic(Red);
        Assert.True(Glow(rig).IsFading);
        Assert.NotEqual(ArtworkTint.Deepen(Red), Glow(rig).Bottom);
        Pump(() => !Glow(rig).IsFading);
        AssertSeen(rig, Red);

        rig.Window.SetMusic(null);
        Assert.Equal(Visibility.Visible, Glow(rig).Visibility);
        Pump(() => !Glow(rig).IsFading);
        Assert.Equal(Colors.Black, Glow(rig).Bottom);
        AssertBlack(rig);
    });

    [Fact]
    public void TheColourGrowsWithTheOpeningAndGoesWithTheClosing() => RunOnSta(() =>
    {
        using var rig = new Rig(reduceMotion: false);
        rig.Play(Song(Blue));
        while (rig.Window.IsMoving)
        {
            Assert.Equal(Visibility.Collapsed, Glow(rig).Visibility); // only the closed pill gets wider
            rig.Window.Advance(1.0 / 120);
        }

        rig.Settle();
        foreach (var opening in new[] { true, false })
        {
            rig.Island.Toggle();
            List<double> seen = [];
            while (rig.Window.IsMoving)
            {
                seen.Add(Glow(rig).Grown);
                rig.Window.Advance(1.0 / 120);
            }

            Assert.All(seen, grown => Assert.InRange(grown, 0, 1));
            Assert.Contains(seen, grown => grown is > 0.2 and < 0.8);
            Assert.True(opening ? seen[0] < 0.1 : seen[0] > 0.9, $"It started at {seen[0]}.");
            rig.Settle();
            if (opening)
                AssertSeen(rig, Blue);
        }

        AssertBlack(rig);
    });

    // ---- pixels -------------------------------------------------------------------------------------------------------

    [Theory]
    [InlineData(IslandStyle.Pill)]
    [InlineData(IslandStyle.Notch)]
    public void TheTopStaysBlackAndTheBottomIsColoured(IslandStyle style) => RunOnSta(() =>
    {
        using var rig = new Rig();
        rig.UseStyle(style);
        rig.Play(Song(Blue));
        rig.Open(true);
        var glow = Glow(rig);

        // The element alone: the pages lie over it in the window.
        var (width, height) = ((int)glow.ActualWidth, (int)glow.ActualHeight);
        var shot = new RenderTargetBitmap(width, height, 96, 96, PixelFormats.Pbgra32);
        shot.Render(glow);

        Color At(int y)
        {
            var pixel = new byte[4];
            shot.CopyPixels(new Int32Rect(width / 2, y, 1, 1), pixel, 4, 0);
            return Color.FromRgb(pixel[2], pixel[1], pixel[0]);
        }

        Assert.Equal(Colors.Black, At(2));
        Assert.Equal(Colors.Black, At(30));
        var deep = ArtworkTint.Deepen(Blue);
        var bottom = At(height - 3);
        Assert.InRange(bottom.B, deep.B - 6, deep.B + 2);
        Assert.InRange(bottom.R, deep.R - 4, deep.R + 2);
    });

    // ---- pictures for the owner ---------------------------------------------------------------------------------------

    [Fact]
    public void RendersTheColouredIslandForReview()
    {
        var dir = System.Environment.GetEnvironmentVariable("LUNAR_SHOTS");
        if (string.IsNullOrEmpty(dir))
            Assert.Skip("Renders PNGs for a person to look at; set LUNAR_SHOTS to a folder to run it.");
        RunOnSta(() =>
        {
            (string Name, Color Tint)[] pictures = [("blue", Blue), ("red", Red), ("green", Color.FromRgb(60, 170, 90))];
            foreach (var style in new[] { IslandStyle.Pill, IslandStyle.Notch })
            {
                foreach (var (name, tint) in pictures)
                {
                    using var rig = new Rig();
                    rig.UseStyle(style);
                    rig.Play(Song(tint));
                    rig.Clicks.Open(IslandActivity.MediaPlaying);
                    Pump(() => rig.Island.State == IslandVisualState.Expanded);
                    rig.Settle();
                    Save(rig.PillBorder, Path.Combine(dir, $"music-{style}-{name}-card.png".ToLowerInvariant()));
                    rig.Island.ShowPages();
                    rig.Settle();
                    foreach (var page in new[] { IslandPage.Media, IslandPage.System, IslandPage.Pomodoro })
                    {
                        rig.Navigation.GoTo((int)page);
                        rig.Settle();
                        Save(rig.PillBorder, Path.Combine(dir, $"music-{style}-{name}-{page}.png".ToLowerInvariant()));
                    }
                }
            }
        });
    }

    private static void Save(Border pill, string path)
    {
        var size = pill.RenderSize;
        var visual = new DrawingVisual();
        using (var draw = visual.RenderOpen())
        {
            draw.DrawRectangle(Brushes.LightSteelBlue, null, new Rect(size));
            draw.DrawRectangle(new VisualBrush(pill), null, new Rect(size));
        }

        var shot = new RenderTargetBitmap((int)size.Width * 2, (int)size.Height * 2, 192, 192, PixelFormats.Pbgra32);
        shot.Render(visual);
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(shot));
        using var file = File.Create(path);
        encoder.Save(file);
    }
}
