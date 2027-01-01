using System.ComponentModel;
using System.IO;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Lunar.Application.Abstractions.Shell;
using Lunar.Application.Abstractions.System;
using Lunar.Application.Notifications;
using Lunar.Application.Settings.Models;
using Lunar.Application.Shell;
using Lunar.Application.Shell.Models;
using Lunar.Desktop.Features.Notifications;
using Lunar.Desktop.Resources;
using Lunar.Desktop.Shell;
using Lunar.Desktop.UITests.Accessibility;
using Lunar.Domain.Shared;
using Xunit;
using static Lunar.Desktop.UITests.Shell.IslandLookTests;

namespace Lunar.Desktop.UITests.Shell;

// FE-61 (ADR-0045): Windows' notifications as cards in the island. The feed, the sound and the clock are replaced; whether Windows' own notifications
// arrive is a test of the adapter and the owner's manual check.
public sealed class IslandNotificationsTests
{
    private sealed class Feed : INotificationFeed
    {
        private uint _id;

        public event Action<AppNotification>? Arrived;

        public bool Running { get; private set; }

        public Result Start()
        {
            Running = true;
            return Result.Success();
        }

        public void Stop() => Running = false;

        public void Say(string title, string body = "Text", string? appId = "App!Id", byte[]? icon = null) =>
            Arrived?.Invoke(new AppNotification(++_id, appId, "WhatsApp", title, body, icon, DateTimeOffset.UnixEpoch));

        public void Dispose() => Stop();
    }

    private sealed class TestTime : TimeProvider
    {
        private TimeSpan _passed = TimeSpan.FromHours(1);

        public override long TimestampFrequency => TimeSpan.TicksPerSecond;

        public override long GetTimestamp() => _passed.Ticks;

        public override DateTimeOffset GetUtcNow() => DateTimeOffset.UnixEpoch + _passed;

        public void Advance(TimeSpan by) => _passed += by;
    }

    private sealed class Watcher : IPointerClickWatcher
    {
        public event Action<PointerClick>? Clicked
        {
            add { }
            remove { }
        }

        public bool Running { get; private set; }

        public Result Start()
        {
            Running = true;
            return Result.Success();
        }

        public void Stop() => Running = false;

        public void Dispose() => Stop();
    }

    private sealed class Setup : IDisposable
    {
        public Setup(IslandStyle style = IslandStyle.Pill, bool explained = true, bool reduceMotion = true)
        {
            Rig = new Rig(reduceMotion: reduceMotion);
            Rig.UseStyle(style);
            Rig.Rest();
            if (explained)
                Set(n => n with { Explained = true });
            Rig.Shell.SetCards(new Dictionary<IslandActivity, FrameworkElement>(Rig.Cards) { [IslandActivity.Notification] = Card });
            Queue = new NotificationQueue(Time);
            Notifications = new IslandNotifications(Rig.Island, Rig.Activity, Rig.Shell, Card, Feed, Queue, Rig.Settings, _ => Task.FromResult(Silent),
                () => Sounds++, Opened.Add, () => Hidden, () => Dropping, Timer, Time, Rig.Post);
            Rig.Island.PropertyChanged += OnIslandChanged;
        }

        public Rig Rig { get; }

        public NotificationCard Card { get; } = new();

        public Feed Feed { get; } = new();

        public TestTime Time { get; } = new();

        public Features.MediaPillTests.FakeTimer Timer { get; } = new();

        public NotificationQueue Queue { get; }

        public IslandNotifications Notifications { get; }

        public bool Silent { get; set; }

        public bool Hidden { get; set; }

        public bool Dropping { get; set; }

        public int Sounds { get; private set; }

        public List<string> Opened { get; } = [];

        /// <summary>How often the island has begun to close.</summary>
        public int Closings { get; private set; }

        public string? Title => Card.Face?.Title;

        private void OnIslandChanged(object? sender, PropertyChangedEventArgs e)
        {
            if (e.PropertyName == nameof(IslandViewModel.State) && Rig.Island.State == IslandVisualState.Collapsing)
                Closings++;
        }

        public void Until(IslandVisualState state)
        {
            Pump(() =>
            {
                Rig.Window.Advance(1.0 / 120);
                return Rig.Island.State == state && !Rig.Window.IsMoving;
            });
            Rig.Settle();
        }

        /// <summary>The time that runs now passes.</summary>
        public void Pass()
        {
            Time.Advance(Timer.Pending ?? throw new InvalidOperationException("No time runs."));
            Timer.Fire();
            Rig.Settle();
        }

        public void Pointer(bool over)
        {
            Card.RaiseEvent(new MouseEventArgs(Mouse.PrimaryDevice, 0) { RoutedEvent = over ? Mouse.MouseEnterEvent : Mouse.MouseLeaveEvent });
            Rig.Settle();
        }

        public void Set(Func<NotificationSettings, NotificationSettings> change)
        {
            Wait(Rig.Settings.UpdateAsync(s => s with { Notifications = change(s.Notifications) }, CancellationToken.None));
            Rig.Settle();
        }

        public void Dispose()
        {
            Notifications.Dispose();
            Rig.Dispose();
        }
    }

    [Theory]
    [InlineData(IslandStyle.Pill)]
    [InlineData(IslandStyle.Notch)]
    public void ItOpensTheClosedIslandAndClosesItAgain(IslandStyle style) => RunOnSta(() =>
    {
        using var setup = new Setup(style);
        Assert.True(setup.Feed.Running);
        setup.Feed.Say("Ana", "See you at seven");
        setup.Until(IslandVisualState.Expanded);

        Assert.Equal(IslandActivity.Notification, setup.Rig.Island.Card);
        Assert.True(setup.Card.IsVisible);
        Assert.Equal(("WhatsApp", "Ana", "See you at seven"), (setup.Card.Face!.App, setup.Card.Face.Title, setup.Card.Face.Body));
        Assert.Equal(1, setup.Sounds);
        Assert.Equal(IslandNotifications.ShownFor, setup.Timer.Pending);
        Assert.Equal("WhatsApp, Ana, See you at seven", setup.Card.Face.Spoken);
        AutomationAudit.AssertAccessible(setup.Card);

        setup.Pass();
        setup.Until(IslandVisualState.Idle);
        Assert.Null(setup.Notifications.Shown);
        Assert.Null(setup.Card.Face); // the text goes with the card
        Assert.Null(setup.Rig.Island.Card);
        Assert.Null(setup.Timer.Pending);
    });

    [Theory]
    [InlineData(IslandStyle.Pill)]
    [InlineData(IslandStyle.Notch)]
    public void ThreeAtOnceAreShownOneAfterTheOtherInOneOpening(IslandStyle style) => RunOnSta(() =>
    {
        using var setup = new Setup(style);
        setup.Feed.Say("One");
        setup.Feed.Say("Two", string.Join(' ', Enumerable.Repeat("a long text", 40)));
        setup.Feed.Say(string.Join(' ', Enumerable.Repeat("Three", 20)), string.Empty);
        setup.Until(IslandVisualState.Expanded);
        var size = setup.Rig.PillBorder.RenderSize;
        Assert.Equal("One", setup.Title);
        Assert.Equal(IslandNotifications.ShownForWhileMoreWait, setup.Timer.Pending);

        setup.Pass();
        Assert.Equal("Two", setup.Title);
        Assert.Equal(size, setup.Rig.PillBorder.RenderSize);
        Assert.Equal(IslandNotifications.ShownForWhileMoreWait, setup.Timer.Pending);

        setup.Pass();
        Assert.StartsWith("Three", setup.Title, StringComparison.Ordinal);
        Assert.Equal(size, setup.Rig.PillBorder.RenderSize);
        Assert.Equal(IslandNotifications.ShownFor, setup.Timer.Pending);
        Assert.Equal(IslandVisualState.Expanded, setup.Rig.Island.State);
        Assert.Equal(0, setup.Closings);
        Assert.Equal(3, setup.Sounds);

        setup.Pass();
        setup.Until(IslandVisualState.Idle);
        Assert.Equal(1, setup.Closings);
    });

    [Fact]
    public void OneThatArrivesMeanwhileShortensTheTime() => RunOnSta(() =>
    {
        using var setup = new Setup();
        setup.Feed.Say("One");
        setup.Until(IslandVisualState.Expanded);
        setup.Time.Advance(TimeSpan.FromSeconds(2));
        setup.Feed.Say("Two");
        Assert.Equal(TimeSpan.FromSeconds(1), setup.Timer.Pending);
        setup.Time.Advance(TimeSpan.FromSeconds(4));
        setup.Feed.Say("Three");
        Assert.Equal(TimeSpan.Zero, setup.Timer.Pending);
        Assert.Equal("One", setup.Title);
    });

    [Fact]
    public void AnIslandThatTheUserHasOpenedIsNotDisturbed() => RunOnSta(() =>
    {
        using var setup = new Setup();
        setup.Rig.Open(true);
        setup.Feed.Say("One");
        setup.Rig.Settle();
        Assert.Null(setup.Notifications.Shown);
        Assert.Null(setup.Rig.Island.Card);

        setup.Rig.Open(false);
        Assert.Null(setup.Notifications.Shown);
        Assert.Equal(IslandNotifications.Pause, setup.Timer.Pending);
        setup.Pass();
        setup.Until(IslandVisualState.Expanded);
        Assert.Equal("One", setup.Title);
    });

    [Fact]
    public void AHiddenIslandKeepsThemUntilItIsBack() => RunOnSta(() =>
    {
        using var setup = new Setup { Hidden = true };
        setup.Feed.Say("One");
        setup.Feed.Say("Two");
        setup.Rig.Settle();
        Assert.Equal(IslandVisualState.Idle, setup.Rig.Island.State);

        setup.Hidden = false;
        setup.Notifications.TryAgain();
        setup.Pass();
        setup.Until(IslandVisualState.Expanded);
        Assert.Equal("One", setup.Title);

        setup.Hidden = true; // a film starts: the island is closed first, and not by hand
        setup.Rig.Island.Collapse();
        setup.Until(IslandVisualState.Idle);
        Assert.Equal(1, setup.Queue.Count);
        setup.Hidden = false;
        setup.Notifications.TryAgain();
        setup.Pass();
        setup.Until(IslandVisualState.Expanded);
        Assert.Equal("Two", setup.Title);
    });

    [Fact]
    public void FilesOverTheIslandComeFirst() => RunOnSta(() =>
    {
        using var setup = new Setup { Dropping = true };
        setup.Feed.Say("One");
        setup.Pass();
        Assert.Equal(IslandVisualState.Idle, setup.Rig.Island.State);
        setup.Dropping = false;
        setup.Pass();
        setup.Until(IslandVisualState.Expanded);
        Assert.Equal("One", setup.Title);
    });

    [Fact]
    public void SomeoneWhoWantsSilenceSeesNone() => RunOnSta(() =>
    {
        using var setup = new Setup { Silent = true };
        setup.Feed.Say("One");
        setup.Rig.Settle();
        Assert.Equal(IslandVisualState.Idle, setup.Rig.Island.State);
        Assert.Equal((0, 0), (setup.Queue.Count, setup.Sounds));
    });

    [Fact]
    public void AClickOpensTheAppAndClosesTheCard() => RunOnSta(() =>
    {
        using var setup = new Setup();
        setup.Feed.Say("One");
        setup.Feed.Say("Two", appId: null);
        setup.Until(IslandVisualState.Expanded);
        setup.Card.RequestClick();
        Assert.Equal("App!Id", Assert.Single(setup.Opened));
        setup.Until(IslandVisualState.Idle);

        setup.Pass(); // the other one still has its turn
        setup.Until(IslandVisualState.Expanded);
        Assert.Equal("Two", setup.Title);
        setup.Card.RequestClick();
        Assert.Single(setup.Opened);
        setup.Until(IslandVisualState.Idle);
    });

    [Fact]
    public void ClosedByHandDropsWhatWaits() => RunOnSta(() =>
    {
        using var setup = new Setup();
        setup.Feed.Say("One");
        setup.Feed.Say("Two");
        setup.Until(IslandVisualState.Expanded);
        setup.Rig.Island.Collapse();
        setup.Until(IslandVisualState.Idle);
        Assert.Equal(0, setup.Queue.Count);
        Assert.Null(setup.Timer.Pending);
        Assert.Null(setup.Notifications.Shown);
    });

    [Fact]
    public void AllPagesGiveTheIslandBackToTheUser() => RunOnSta(() =>
    {
        using var setup = new Setup();
        using var watcher = new Watcher();
        using var outside = new OutsideClickController(setup.Rig.Window, setup.Rig.Island, watcher, setup.Rig.Settings,
            new IslandGuardSet(setup.Rig.Island.SetGuards), new Features.MediaPillTests.FakeTimer(), setup.Rig.Post);
        setup.Feed.Say("One");
        setup.Feed.Say("Two");
        setup.Until(IslandVisualState.Expanded);
        Assert.False(watcher.Running); // a click in another app does not close the card

        Assert.True(setup.Rig.Island.ShowPages());
        setup.Rig.Rest();
        Assert.Null(setup.Notifications.Shown);
        Assert.Null(setup.Timer.Pending);
        Assert.Equal(0, setup.Queue.Count);
        Assert.Equal(IslandVisualState.Expanded, setup.Rig.Island.State);
        Assert.True(watcher.Running);
    });

    [Fact]
    public void ThePointerOverTheCardHoldsIt() => RunOnSta(() =>
    {
        using var setup = new Setup();
        setup.Feed.Say("One");
        setup.Until(IslandVisualState.Expanded);
        setup.Time.Advance(TimeSpan.FromSeconds(4.5));
        setup.Pointer(over: true);
        Assert.Null(setup.Timer.Pending);
        setup.Time.Advance(TimeSpan.FromSeconds(30));
        setup.Pointer(over: false);
        Assert.Equal(IslandNotifications.AfterPointer, setup.Timer.Pending);
        setup.Pass();
        setup.Until(IslandVisualState.Idle);
    });

    [Fact]
    public void WithoutContentOnlyTheAppIsNamed() => RunOnSta(() =>
    {
        using var setup = new Setup();
        setup.Set(n => n with { ShowContent = false });
        setup.Feed.Say("Secret title", "Secret text");
        setup.Until(IslandVisualState.Expanded);
        Assert.Equal("WhatsApp, " + Strings.Get("Notification.New"), setup.Card.Face!.Spoken);
    });

    [Fact]
    public void ARecordingDoesNotHoldItBackButKeepsItQuiet() => RunOnSta(() =>
    {
        using var setup = new Setup();
        setup.Rig.Record(true);
        setup.Feed.Say("One");
        setup.Until(IslandVisualState.Expanded);
        Assert.Equal(0, setup.Sounds);

        setup.Rig.Record(false); // another activity that ends does not close it
        Assert.Equal(IslandVisualState.Expanded, setup.Rig.Island.State);
        Assert.Equal("One", setup.Title);
    });

    [Fact]
    public void TheFirstTimeLunarExplainsItself() => RunOnSta(() =>
    {
        using var setup = new Setup(explained: false);
        setup.Feed.Say("One");
        setup.Until(IslandVisualState.Expanded);
        Assert.Equal(("Lunar", Strings.Get("Notification.ExplainTitle")), (setup.Card.Face!.App, setup.Title));
        Assert.Equal(IslandNotifications.ExplainedFor, setup.Timer.Pending);
        Pump(() => setup.Rig.Settings.Current.Notifications.Explained);

        setup.Pass();
        Assert.Equal("One", setup.Title);
        setup.Pass();
        setup.Until(IslandVisualState.Idle);
        setup.Feed.Say("Two");
        setup.Until(IslandVisualState.Expanded);
        Assert.Equal("Two", setup.Title);
    });

    [Fact]
    public void NothingIsExplainedWhenWindowsBannersStay() => RunOnSta(() =>
    {
        using var setup = new Setup(explained: false);
        setup.Set(n => n with { HideBanners = false });
        setup.Feed.Say("One");
        setup.Until(IslandVisualState.Expanded);
        Assert.Equal("One", setup.Title);
        Assert.False(setup.Rig.Settings.Current.Notifications.Explained);
    });

    [Fact]
    public void TheSwitchStopsEverythingAtOnce() => RunOnSta(() =>
    {
        using var setup = new Setup();
        setup.Feed.Say("One");
        setup.Feed.Say("Two");
        setup.Until(IslandVisualState.Expanded);
        setup.Set(n => n with { Enabled = false });
        setup.Until(IslandVisualState.Idle);
        Assert.False(setup.Feed.Running);
        Assert.Equal(0, setup.Queue.Count);
        setup.Feed.Say("Late");
        setup.Rig.Settle();
        Assert.Equal(IslandVisualState.Idle, setup.Rig.Island.State);

        setup.Set(n => n with { Enabled = true });
        Assert.True(setup.Feed.Running);
    });

    [Fact]
    public void TheNextOneDropsInWhileTheLastOneLeaves() => RunOnSta(() =>
    {
        using var setup = new Setup(reduceMotion: false);
        setup.Feed.Say("One");
        setup.Feed.Say("Two");
        setup.Until(IslandVisualState.Expanded);
        setup.Time.Advance(IslandNotifications.ShownForWhileMoreWait);
        setup.Timer.Fire();
        Assert.Equal(("One", "Two"), (setup.Card.Leaving?.Title, setup.Title));
        Pump(() => setup.Card.Leaving is null);
        Assert.Equal("Two", setup.Title);
    });

    [Fact]
    public void WithReducedMotionItIsThereAtOnce() => RunOnSta(() =>
    {
        using var setup = new Setup();
        setup.Feed.Say("One");
        setup.Feed.Say("Two");
        setup.Until(IslandVisualState.Expanded);
        setup.Time.Advance(IslandNotifications.ShownForWhileMoreWait);
        setup.Timer.Fire();
        Assert.Null(setup.Card.Leaving);
        Assert.Equal("Two", setup.Title);
    });

    private static byte[] Icon()
    {
        var pixels = new byte[48 * 48 * 4];
        for (var i = 0; i < pixels.Length; i += 4)
            (pixels[i], pixels[i + 1], pixels[i + 2], pixels[i + 3]) = (102, 211, 37, 255);
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(BitmapSource.Create(48, 48, 96, 96, PixelFormats.Bgra32, null, pixels, 48 * 4)));
        using var stream = new MemoryStream();
        encoder.Save(stream);
        return stream.ToArray();
    }

    /// <summary>Opt-in: pictures of the card in both styles, for a person to look at.</summary>
    [Fact]
    public void RendersTheCard()
    {
        var dir = System.Environment.GetEnvironmentVariable("LUNAR_SHOTS");
        if (string.IsNullOrEmpty(dir))
            Assert.Skip("Renders PNGs for a person to look at; set LUNAR_SHOTS to a folder to run it.");
        RunOnSta(() =>
        {
            foreach (var style in new[] { IslandStyle.Pill, IslandStyle.Notch })
            {
                using var setup = new Setup(style, reduceMotion: false);
                setup.Feed.Say("Ana", "Are we still meeting at seven? I will be a little late, so please go in without me and keep a seat.", icon: Icon());
                setup.Feed.Say("Build finished", "All checks have passed.");
                setup.Until(IslandVisualState.Expanded);
                Save(setup.Rig, dir, $"notification-{style}-content.png");

                setup.Time.Advance(IslandNotifications.ShownForWhileMoreWait);
                setup.Timer.Fire();
                setup.Card.Place(0.5);
                setup.Rig.Window.UpdateLayout();
                Save(setup.Rig, dir, $"notification-{style}-drop.png");

                Pump(() => setup.Card.Leaving is null);
                setup.Rig.Settle();
                Save(setup.Rig, dir, $"notification-{style}-no-icon.png");
            }
        });
    }

    private static void Save(Rig rig, string dir, string name)
    {
        var shot = new RenderTargetBitmap((int)rig.PillBorder.ActualWidth * 2, (int)rig.PillBorder.ActualHeight * 2, 192, 192, PixelFormats.Pbgra32);
        var visual = new DrawingVisual();
        using (var draw = visual.RenderOpen())
        {
            draw.DrawRectangle(Brushes.LightSteelBlue, null, new Rect(rig.PillBorder.RenderSize));
            draw.DrawRectangle(new VisualBrush(rig.PillBorder), null, new Rect(rig.PillBorder.RenderSize));
        }

        shot.Render(visual);
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(shot));
        using var file = File.Create(Path.Combine(dir, name.ToLowerInvariant()));
        encoder.Save(file);
    }
}
