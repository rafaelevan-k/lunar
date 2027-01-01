using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Lunar.Application.Settings.Models;
using Lunar.Desktop.Controls;
using Lunar.Desktop.Shell;
using Xunit;
using static Lunar.Desktop.UITests.Shell.IslandLookTests;

namespace Lunar.Desktop.UITests.Shell;

// FE-52 (ADR-0037): the second running activity beside the closed island. Real clicks around it on a real desktop are the owner's manual check.
public sealed class SecondActivityTests
{
    private static readonly Color Picture = Color.FromRgb(200, 60, 120);

    [Theory]
    [InlineData(false, false, false, false, IslandActivity.Eyes)]
    [InlineData(true, false, false, false, IslandActivity.Eyes)]
    [InlineData(false, false, false, true, IslandActivity.Eyes)]
    [InlineData(true, false, true, false, IslandActivity.FocusCountdown)]
    [InlineData(true, true, true, true, IslandActivity.Translating)]
    [InlineData(false, true, false, true, IslandActivity.MediaPlaying)]
    [InlineData(false, false, true, true, IslandActivity.MediaPlaying)]
    [InlineData(true, false, true, true, IslandActivity.FocusCountdown)]
    public void TheNextActivityInTheSameOrderIsSecond(bool recording, bool translating, bool focus, bool media, IslandActivity second)
    {
        Assert.Equal(second, IslandActivitySelector.ChooseSecond(recording, translating, focus, media));
        if (second != IslandActivity.Eyes)
            Assert.NotEqual(second, IslandActivitySelector.Choose(recording, translating, focus, media));
    }

    private static Rect PlaceOf(Rig rig, FrameworkElement element) => element.TransformToAncestor(rig.Window).TransformBounds(new Rect(element.RenderSize));

    private static void Advance(Rig rig, IslandVisualState state) => Pump(() =>
    {
        rig.Window.Advance(1.0 / 120);
        return rig.Island.State == state && !rig.Window.IsMoving;
    });

    [Theory]
    [InlineData(IslandStyle.Pill, 36)]
    [InlineData(IslandStyle.Notch, 32)]
    public void ItStandsBesideThePillWhichStaysInTheMiddle(IslandStyle style, double height) => RunOnSta(() =>
    {
        using var rig = new Rig();
        rig.UseStyle(style);
        rig.RunFocus(true);
        rig.Rest();
        Assert.Equal(Visibility.Collapsed, rig.SecondCircle.Visibility); // one activity: no circle
        var alone = PlaceOf(rig, rig.PillBorder);

        rig.Play(Song(Picture));
        rig.Rest();

        Assert.Equal(IslandActivity.FocusCountdown, rig.Activity.Current);
        Assert.Equal(IslandActivity.MediaPlaying, rig.SecondCircle.Activity);
        Assert.True(rig.SecondCircle.IsVisible);
        Assert.Equal(alone, PlaceOf(rig, rig.PillBorder)); // the pill did not move aside
        var circle = PlaceOf(rig, rig.SecondCircle);
        Assert.Equal(new Size(height, height), circle.Size);
        Assert.Equal(alone.Right + IslandWindow.SecondGap, circle.Left, 1.0);
        Assert.Equal(alone.Top, circle.Top, 0.5);
        Assert.True(circle.Right <= rig.Window.ActualWidth);
        Assert.Equal("Music is also playing", AutomationProperties.GetName(rig.SecondCircle));
        Assert.False(rig.SecondCircle.Focusable);

        // Between and around: nothing of Lunar, so a click there belongs to the app behind.
        var root = (UIElement)rig.Window.Content;
        Assert.Null(root.InputHitTest(new Point(alone.Right + 3, 10)));
        Assert.Null(root.InputHitTest(new Point(circle.Left + 1, circle.Top + 1)));
        Assert.Null(root.InputHitTest(new Point(circle.Right + 3, 10)));
        Assert.NotNull(root.InputHitTest(new Point(circle.Left + (height / 2), height / 2)));

        rig.Play();
        Pump(() => rig.SecondCircle.Activity == IslandActivity.Eyes || FirePause(rig));
        Assert.Equal(Visibility.Collapsed, rig.SecondCircle.Visibility);
    });

    // The media pill stays for three seconds after the music stops; the test fires that timer.
    private static bool FirePause(Rig rig)
    {
        rig.Timer.Fire();
        return false;
    }

    [Fact]
    public void ItFollowsAWiderPillAndGoesAwayWhileTheIslandIsOpen() => RunOnSta(() =>
    {
        using var rig = new Rig(reduceMotion: false);
        rig.Play(Song(Picture));
        rig.RunFocus(true);
        rig.Rest();
        Assert.Equal(IslandActivity.MediaPlaying, rig.SecondCircle.Activity);
        var before = rig.SecondCircle.Left;

        rig.Record(true); // the pill grows from 160 to 232
        Assert.Equal(IslandActivity.FocusCountdown, rig.SecondCircle.Activity);
        while (rig.Window.IsMoving)
        {
            rig.Window.Advance(1.0 / 120);
            Assert.Equal(198 + (rig.Window.OutlineSize.Width / 2) + IslandWindow.SecondGap, rig.SecondCircle.Left, 1.0);
        }

        Assert.Equal(before + 36, rig.SecondCircle.Left, 1.0);

        rig.Island.Toggle();
        Assert.Equal(Visibility.Collapsed, rig.SecondCircle.Visibility); // from the first frame
        Advance(rig, IslandVisualState.Expanded);
        rig.Island.Toggle();
        Assert.Equal(Visibility.Collapsed, rig.SecondCircle.Visibility);
        Advance(rig, IslandVisualState.Idle);
        Assert.True(rig.SecondCircle.IsVisible);
        Assert.Equal("A Pomodoro is also running", AutomationProperties.GetName(rig.SecondCircle));
    });

    [Fact]
    public void AClickOpensThatActivityAndNotTheOneInThePill() => RunOnSta(() =>
    {
        using var rig = new Rig();
        rig.RunFocus(true);
        rig.Play(Song(Picture));
        rig.Rest();

        ((System.Windows.Automation.Provider.IInvokeProvider)new ButtonAutomationPeer(rig.SecondCircle).GetPattern(PatternInterface.Invoke)).Invoke();
        Advance(rig, IslandVisualState.Expanded);

        Assert.Same(rig.Cards[IslandActivity.MediaPlaying], rig.Shell.ShownCard);
    });

    [Fact]
    public void TheRingEmptiesClockwise() => RunOnSta(() =>
    {
        // What is left at a quarter, half and three quarters, looked at on the ring at 45, 135, 225 and 315 degrees.
        foreach (var (passed, seen) in new[] { (0d, new[] { true, true, true, true }), (0.25, [false, true, true, true]), (0.5, [false, false, true, true]), (0.75, [false, false, false, true]), (1d, [false, false, false, false]) })
        {
            var ring = new ProgressRing { Width = 40, Height = 40, ElapsedPart = passed, RingBrush = Brushes.White };
            ring.Measure(new Size(40, 40));
            ring.Arrange(new Rect(0, 0, 40, 40));
            var shot = new RenderTargetBitmap(40, 40, 96, 96, PixelFormats.Pbgra32);
            shot.Render(ring);
            for (var i = 0; i < 4; i++)
            {
                var angle = (45 + (i * 90)) * Math.PI / 180;
                var pixel = new byte[4];
                shot.CopyPixels(new Int32Rect((int)(20 + (18.5 * Math.Sin(angle))), (int)(20 - (18.5 * Math.Cos(angle))), 1, 1), pixel, 4, 0);
                Assert.True(seen[i] == pixel[3] > 100, $"{passed} at {45 + (i * 90)}: {pixel[3]}");
            }
        }
    });

    /// <summary>The closed island on a light background, twice as large.</summary>
    internal static void SavePicture(Rig from, string dir, string name)
    {
        var root = (FrameworkElement)from.Window.Content;
        var visual = new DrawingVisual();
        using (var draw = visual.RenderOpen())
        {
            draw.DrawRectangle(Brushes.LightSteelBlue, null, new Rect(root.RenderSize));
            draw.DrawRectangle(new VisualBrush(root) { Stretch = Stretch.None, AlignmentX = AlignmentX.Left, AlignmentY = AlignmentY.Top, ViewboxUnits = BrushMappingMode.Absolute, Viewbox = new Rect(root.RenderSize) }, null, new Rect(root.RenderSize));
        }

        var shot = new RenderTargetBitmap((int)root.ActualWidth * 2, (int)root.ActualHeight * 2, 192, 192, PixelFormats.Pbgra32);
        shot.Render(visual);
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(shot));
        using var file = File.Create(System.IO.Path.Combine(dir, name.ToLowerInvariant() + ".png"));
        encoder.Save(file);
    }

    /// <summary>Opt-in: pictures of two activities in both styles, for a person to look at.</summary>
    [Fact]
    public void RendersTwoActivities()
    {
        var dir = System.Environment.GetEnvironmentVariable("LUNAR_RENDER_DIR");
        if (string.IsNullOrEmpty(dir))
            Assert.Skip("Renders PNGs for a person to look at; set LUNAR_RENDER_DIR to a folder to run it.");
        RunOnSta(() =>
        {
            foreach (var style in new[] { IslandStyle.Pill, IslandStyle.Notch })
            {
                using var rig = new Rig();
                rig.UseStyle(style);
                rig.Play(Song(Picture));
                rig.RunFocus(true);
                rig.Rest();
                Save(rig, "media");
                rig.Record(true);
                rig.Rest();
                Save(rig, "focus");
                rig.SecondCircle.Show(IslandActivity.Translating);
                rig.Settle();
                Save(rig, "translate");

                void Save(Rig from, string name) => SavePicture(from, dir, $"second-{style}-{name}");
            }
        });
    }
}
