using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using Lunar.Application.Settings.Models;
using Lunar.Desktop.Shell;
using Xunit;
using static Lunar.Desktop.UITests.Shell.IslandLookTests;

namespace Lunar.Desktop.UITests.Shell;

/// <summary>
/// The owner's finding of 2027-01-01: closing the island while music or a focus session ran ended with a jump. The window lost its height while the
/// pill was still as wide as the panel, and Windows showed that frame.
/// </summary>
public sealed class CollapseOnScreenTests
{
    private const int Left = 560;
    private const int Wide = 800;
    private const int High = 520;

    private static void Start(Rig rig, IslandStyle style, string what)
    {
        rig.UseStyle(style);
        if (what.StartsWith("media", StringComparison.Ordinal))
            rig.Play(Song(Color.FromRgb(200, 40, 110)));
        if (what.StartsWith("focus", StringComparison.Ordinal))
            rig.RunFocus(true);
        rig.Navigation.GoTo(what == "eyes" ? 0 : (int)IslandPage.Media);
        rig.Rest();
    }

    private static void Open(Rig rig, string what)
    {
        if (what.EndsWith("card", StringComparison.Ordinal))
            rig.Clicks.Open(what.StartsWith("media", StringComparison.Ordinal) ? IslandActivity.MediaPlaying : IslandActivity.FocusCountdown);
        else
            rig.Island.Toggle();
    }

    [Theory]
    [InlineData(IslandStyle.Pill, "eyes")]
    [InlineData(IslandStyle.Pill, "media-card")]
    [InlineData(IslandStyle.Pill, "focus-card")]
    [InlineData(IslandStyle.Pill, "media-page")]
    [InlineData(IslandStyle.Notch, "media-card")]
    [InlineData(IslandStyle.Notch, "media-page")]
    public void ThePillHasItsOwnSizeBeforeTheWindowLosesItsHeight(IslandStyle style, string what) => RunOnSta(() =>
    {
        using var rig = new Rig(reduceMotion: false);
        Start(rig, style, what);
        Open(rig, what);
        rig.Rest();
        Assert.Equal(IslandVisualState.Expanded, rig.Island.State);

        var sizes = new List<Size>();
        rig.Window.SizeChanged += (_, _) => sizes.Add(new Size(rig.PillBorder.Width, rig.PillBorder.Height));
        rig.Island.Collapse();
        rig.Rest();

        Assert.Equal(IslandVisualState.Idle, rig.Island.State);
        Assert.NotEmpty(sizes);
        Assert.All(sizes, size => Assert.Equal(new Size(rig.Island.IdleWidth, rig.Island.IdleHeight), size));
    });

    [Fact]
    public void TheSoundBarsComeInWhenTheCardHasNearlyGone() => RunOnSta(() =>
    {
        using var rig = new Rig(reduceMotion: false);
        Start(rig, IslandStyle.Pill, "media-card");
        Open(rig, "media-card");
        rig.Rest();
        var host = Assert.IsType<ContentControl>(rig.MediaView.Parent);

        rig.Island.Collapse();
        Assert.True(host.IsVisible);
        var before = host.Opacity;
        Assert.Equal(0, before);
        while (rig.Window.IsMoving)
        {
            rig.Window.Advance(1.0 / 120);
            Assert.True(host.Opacity >= before, $"{before} then {host.Opacity}");
            before = host.Opacity;
        }

        Assert.Equal(1, host.Opacity);
    });

    /// <summary>Copies of the real screen, in front of a green window: from one picture to the next the closing island never gets larger.</summary>
    [Theory]
    [InlineData(IslandStyle.Pill, "media-card")]
    [InlineData(IslandStyle.Pill, "focus-card")]
    [InlineData(IslandStyle.Notch, "media-card")]
    public void OnTheScreenTheClosingIslandOnlyGetsSmaller(IslandStyle style, string what) => RunOnSta(() =>
    {
        var back = new Window
        {
            WindowStyle = WindowStyle.None,
            ResizeMode = ResizeMode.NoResize,
            Topmost = true,
            ShowActivated = false,
            ShowInTaskbar = false,
            Background = new SolidColorBrush(Color.FromRgb(0, 200, 0)),
            WindowStartupLocation = WindowStartupLocation.Manual,
            Left = 400,
            Top = 0,
            Width = 1100,
            Height = 700
        };
        back.Show();
        try
        {
            using var rig = new Rig(reduceMotion: false);
            Start(rig, style, what);
            for (var cycle = 0; cycle < 3; cycle++)
            {
                Open(rig, what);
                Live(900);
                Assert.Equal(IslandVisualState.Expanded, rig.Island.State);
                var seen = new List<(int Width, int Height)>();
                var stop = false;
                var camera = new Thread(() => Film(seen, ref stop));
                camera.Start();
                Live(60);
                rig.Island.Collapse();
                Live(800);
                Volatile.Write(ref stop, true);
                camera.Join();

                Assert.Equal(IslandVisualState.Idle, rig.Island.State);
                if (seen.Count == 0 || seen[0].Width < rig.Island.IdleWidth || seen[0].Width >= Wide)
                    Assert.Skip("A screen copy on this desktop does not show the test window.");
                for (var i = 1; i < seen.Count; i++)
                    Assert.True(seen[i].Width <= seen[i - 1].Width && seen[i].Height <= seen[i - 1].Height, $"{seen[i - 1]} then {seen[i]}, picture {i} of {seen.Count}");
            }
        }
        finally
        {
            back.Close();
        }
    });

    // The size of everything that is not the green window.
    private static void Film(List<(int Width, int Height)> seen, ref bool stop)
    {
        var screen = GetDC(0);
        var memory = CreateCompatibleDC(screen);
        var bitmap = CreateCompatibleBitmap(screen, Wide, High);
        var old = SelectObject(memory, bitmap);
        var header = new BitmapInfoHeader { Size = (uint)Marshal.SizeOf<BitmapInfoHeader>(), Width = Wide, Height = -High, Planes = 1, BitCount = 32 };
        var pixels = new byte[Wide * High * 4];
        while (!Volatile.Read(ref stop))
        {
            BitBlt(memory, 0, 0, Wide, High, screen, Left, 0, 0x00CC0020);
            _ = GetDIBits(memory, bitmap, 0, High, pixels, ref header, 0);
            int left = Wide, right = -1, top = High, bottom = -1;
            for (var y = 0; y < High; y++)
            {
                for (var x = 0; x < Wide; x++)
                {
                    var i = ((y * Wide) + x) * 4;
                    if (pixels[i] < 30 && pixels[i + 1] > 170 && pixels[i + 2] < 30)
                        continue;
                    (left, right, top, bottom) = (Math.Min(left, x), Math.Max(right, x), Math.Min(top, y), Math.Max(bottom, y));
                }
            }

            if (right >= 0)
                seen.Add((right - left + 1, bottom - top + 1));
        }

        SelectObject(memory, old);
        DeleteObject(bitmap);
        DeleteDC(memory);
        _ = ReleaseDC(0, screen);
    }

    private static void Live(int ms)
    {
        var end = Environment.TickCount64 + ms;
        while (Environment.TickCount64 < end)
        {
            Dispatcher.CurrentDispatcher.Invoke(DispatcherPriority.Background, new Action(() => { }));
            Thread.Sleep(1);
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct BitmapInfoHeader
    {
        public uint Size;
        public int Width;
        public int Height;
        public ushort Planes;
        public ushort BitCount;
        public uint Compression;
        public uint SizeImage;
        public int XPelsPerMeter;
        public int YPelsPerMeter;
        public uint ClrUsed;
        public uint ClrImportant;
    }

    [DllImport("user32.dll")]
    private static extern nint GetDC(nint hwnd);

    [DllImport("user32.dll")]
    private static extern int ReleaseDC(nint hwnd, nint hdc);

    [DllImport("gdi32.dll")]
    private static extern nint CreateCompatibleDC(nint hdc);

    [DllImport("gdi32.dll")]
    private static extern nint CreateCompatibleBitmap(nint hdc, int width, int height);

    [DllImport("gdi32.dll")]
    private static extern nint SelectObject(nint hdc, nint item);

    [DllImport("gdi32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool BitBlt(nint to, int x, int y, int width, int height, nint from, int fromX, int fromY, uint operation);

    [DllImport("gdi32.dll")]
    private static extern int GetDIBits(nint hdc, nint bitmap, uint start, uint lines, byte[] bits, ref BitmapInfoHeader info, uint usage);

    [DllImport("gdi32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool DeleteObject(nint item);

    [DllImport("gdi32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool DeleteDC(nint hdc);
}
