using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Lunar.Application.Abstractions.Media;
using Lunar.Application.Lyrics;
using Lunar.Application.Media.Models;
using Lunar.Application.Media.UseCases;
using Lunar.Application.Settings;
using Lunar.Application.Settings.Models;
using Lunar.Application.Tests.Fakes;
using Lunar.Desktop.Behaviors;
using Lunar.Desktop.Controls;
using Lunar.Desktop.Features.MediaControls;
using Lunar.Desktop.Navigation;
using Lunar.Desktop.Resources;
using Lunar.Desktop.Shell;
using Lunar.Desktop.UITests.Accessibility;
using Lunar.Desktop.UITests.Themes;
using Lunar.Domain.Shared;
using Xunit;
using Look = Lunar.Desktop.UITests.Shell.IslandLookTests;

namespace Lunar.Desktop.UITests.Features;

// FE-62, ADR-0046: the lyrics panel over a real Media page model, tracker, seek and lyrics service. The player, the sources, the clock and the
// timers are fakes, so nothing is played and nothing leaves this PC. Every lyric here is invented.
public sealed class LyricsTests
{
    private sealed class Player : IMediaService
    {
        private readonly TestObservable<IReadOnlyList<MediaSessionSnapshot>> _changes = new();
        private MediaSessionSnapshot[] _sessions = [];

        public List<TimeSpan> Seeks { get; } = [];

        public IObservable<IReadOnlyList<MediaSessionSnapshot>> Changes => _changes;

        public void Set(params MediaSessionSnapshot[] sessions)
        {
            _sessions = sessions;
            _changes.Publish(sessions);
        }

        public Task<Result<IReadOnlyList<MediaSessionSnapshot>>> GetSessionsAsync(CancellationToken ct) =>
            Task.FromResult(Result.Success<IReadOnlyList<MediaSessionSnapshot>>(_sessions));

        public Task<Result> PlayPauseAsync(string sessionId, CancellationToken ct) => Task.FromResult(Result.Success());

        public Task<Result> NextAsync(string sessionId, CancellationToken ct) => Task.FromResult(Result.Success());

        public Task<Result> PreviousAsync(string sessionId, CancellationToken ct) => Task.FromResult(Result.Success());

        // The player goes there at once, and says so when it is asked.
        public Task<Result> SeekAsync(string sessionId, TimeSpan position, CancellationToken ct)
        {
            Seeks.Add(position);
            _sessions =
            [
                .. _sessions.Select(s => new MediaSessionSnapshot(s.Id, s.AppName, s.Title, s.Artist, s.Status, position, s.Duration, s.Capabilities, s.IsCurrent, s.Artwork))
            ];
            return Task.FromResult(Result.Success());
        }

        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }

    private sealed class Source : ILyricsSource
    {
        public Func<LyricsQuery, Task<Result<SongLyrics?>>> Reply { get; set; } = _ => Task.FromResult(Result.Success<SongLyrics?>(null));

        public List<LyricsQuery> Asked { get; } = [];

        public Task<Result<SongLyrics?>> FindAsync(LyricsQuery query, CancellationToken ct)
        {
            Asked.Add(query);
            return Reply(query);
        }

        public void Has(SongLyrics? song) => Reply = _ => Task.FromResult(Result.Success(song));

        public void Fails() => Reply = _ => Task.FromResult(Result.Failure<SongLyrics?>(new OperationError(ErrorCode.DeviceUnavailable, "No.")));
    }

    private sealed class Shifts : ILyricsShifts
    {
        public Dictionary<string, TimeSpan> Kept { get; } = [];

        public bool Fails { get; set; }

        public Task<Result<TimeSpan>> ReadShiftAsync(LyricsQuery query, CancellationToken ct) =>
            Task.FromResult(Result.Success(Kept.GetValueOrDefault(query.Title)));

        public Task<Result> SaveShiftAsync(LyricsQuery query, TimeSpan shift, CancellationToken ct)
        {
            if (Fails)
                return Task.FromResult(Result.Failure(new OperationError(ErrorCode.IoFailure, "No.")));
            Kept[query.Title] = shift;
            return Task.FromResult(Result.Success());
        }
    }

    private sealed class Clock : TimeProvider
    {
        public DateTimeOffset Now { get; set; } = new(2027, 1, 1, 12, 0, 0, TimeSpan.Zero);

        public override DateTimeOffset GetUtcNow() => Now;
    }

    private sealed class Rig : IDisposable
    {
        private readonly MediaSessionTracker _tracker;

        public Rig(Action<Action>? post = null)
        {
            post ??= work => work();
            Settings = new SettingsService(Repository);
            _tracker = new MediaSessionTracker(Player);
            Media = new MediaPageViewModel(_tracker, new MediaTransport(Player), new SeekMedia(Player), post, null, Clock, new ManualTimer());
            Service = new LyricsService(Local, Online, Settings, null, Shifts);
            Model = new LyricsViewModel(Media, Service, "Example service", post, null, Timer);
            Media.UseLyrics(Model);
        }

        public Player Player { get; } = new();

        public Source Local { get; } = new();

        public Source Online { get; } = new();

        public Shifts Shifts { get; } = new();

        public Clock Clock { get; } = new();

        public ManualTimer Timer { get; } = new();

        public UsagePageViewModelTests.Settings Repository { get; } = new();

        public SettingsService Settings { get; }

        public MediaPageViewModel Media { get; }

        public LyricsService Service { get; }

        public LyricsViewModel Model { get; }

        public int Asked => Local.Asked.Count;

        /// <summary>A song plays and the Media page is on screen; the panel is still closed.</summary>
        public Rig Playing(params MediaSessionSnapshot[] sessions)
        {
            Player.Set(sessions);
            Media.InitializeAsync(Ct).GetAwaiter().GetResult();
            Model.SetOnScreen(true);
            return this;
        }

        public Rig Open()
        {
            Assert.False(Model.IsOpen);
            Model.ToggleCommand.Execute(null);
            return this;
        }

        public void Allow(bool allowed) =>
            Assert.True(Settings.UpdateAsync(s => s with { Media = s.Media with { LyricsAllowed = allowed } }, Ct).GetAwaiter().GetResult().IsSuccess);

        public void Advance(double seconds) => Clock.Now += TimeSpan.FromSeconds(seconds);

        public void Dispose()
        {
            Model.Dispose();
            Service.Dispose();
            Media.Dispose();
            _tracker.Dispose();
            Settings.Dispose();
        }
    }

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static MediaSessionSnapshot S(
        string? title = "Paper Boats",
        string? artist = "Nobody",
        MediaPlaybackStatus status = MediaPlaybackStatus.Playing,
        double position = 30,
        int? duration = 200,
        bool seek = true) =>
        new("a", "Player", title, artist, status, duration is null ? null : TimeSpan.FromSeconds(position),
            duration is { } d ? TimeSpan.FromSeconds(d) : null, new MediaCapabilities(true, true, true, seek), true, ReadOnlyMemory<byte>.Empty);

    /// <summary>Lines at 10, 20, 40, 60, … seconds.</summary>
    private static SongLyrics Timed(int lines = 4) => new(
        [.. Enumerable.Range(0, lines).Select(i => new LyricLine(TimeSpan.FromSeconds(i == 0 ? 10.0 : i * 20.0), $"Invented line number {i}"))], true);

    private static SongLyrics Plain(int lines = 3) => new(
        [.. Enumerable.Range(0, lines).Select(i => new LyricLine(TimeSpan.Zero, $"Plain invented line {i}"))], false);

    // ---- when something is looked up -----------------------------------------------------------------------------------

    [Fact]
    public void NothingIsLookedUpWhileThePanelIsClosedOrOffScreen()
    {
        using var rig = new Rig().Playing(S());
        rig.Player.Set(S("Another"));
        Assert.Equal(0, rig.Asked);

        rig.Model.SetOnScreen(false);
        rig.Open();
        rig.Player.Set(S("A third"));
        Assert.Equal(0, rig.Asked);
        Assert.Null(rig.Timer.Pending);

        rig.Model.SetOnScreen(true);
        Assert.Equal(["A third"], rig.Local.Asked.Select(q => q.Title));
    }

    [Fact]
    public void TheSameSongIsLookedUpOnceAndANewOneAgain()
    {
        using var rig = new Rig().Playing(S("Paper Boats (feat. Someone)", "Nobody — Low Tide"));
        rig.Local.Has(Timed());
        rig.Open();
        rig.Player.Set(S("Paper Boats (feat. Someone)", "Nobody — Low Tide", MediaPlaybackStatus.Paused, 50));
        Assert.Equal([new LyricsQuery("Paper Boats", "Nobody", "Low Tide", TimeSpan.FromSeconds(200))], rig.Local.Asked);

        rig.Player.Set(S("Another"));
        Assert.Equal(2, rig.Asked);
    }

    [Fact]
    public void ALengthThatComesLaterDoesNotReplaceLyricsThatMove()
    {
        using var rig = new Rig().Playing(S(duration: null));
        rig.Local.Has(Timed());
        rig.Open();
        rig.Player.Set(S());
        Assert.Equal(1, rig.Asked);
        Assert.Equal(LyricsState.Timed, rig.Model.State);
    }

    [Fact]
    public void ALengthThatComesLaterMayFindTheTimesThatWereMissing()
    {
        using var rig = new Rig().Playing(S(duration: null));
        rig.Local.Has(Plain());
        rig.Open();
        Assert.Equal(LyricsState.Untimed, rig.Model.State);

        rig.Local.Has(Timed());
        rig.Player.Set(S());
        Assert.Equal(2, rig.Asked);
        Assert.Equal(LyricsState.Timed, rig.Model.State);
    }

    [Fact]
    public void AnAnswerAboutTheSongBeforeIsIgnored()
    {
        using var rig = new Rig().Playing(S("First"));
        var slow = new TaskCompletionSource<Result<SongLyrics?>>();
        rig.Local.Reply = _ => slow.Task;
        rig.Open();
        Assert.Equal(LyricsState.Loading, rig.Model.State);

        rig.Local.Has(Plain());
        rig.Player.Set(S("Second"));
        slow.SetResult(Result.Success<SongLyrics?>(Timed()));

        Assert.Equal(LyricsState.Untimed, rig.Model.State);
        Assert.Equal(3, rig.Model.Lines.Count);
    }

    [Theory]
    [InlineData(null, "Nobody")]
    [InlineData("A video", null)]
    public void WithoutATitleOrAnArtistThereAreNoLyricsAndNobodyIsAsked(string? title, string? artist)
    {
        using var rig = new Rig().Playing(S(title, artist)).Open();
        Assert.Equal(LyricsState.NoneFound, rig.Model.State);
        Assert.Equal(0, rig.Asked);
    }

    // ---- permission ----------------------------------------------------------------------------------------------------

    [Fact]
    public void LyricsOnThisPcAreShownWithoutAQuestion()
    {
        using var rig = new Rig().Playing(S());
        rig.Local.Has(Timed());
        rig.Open();
        Assert.Equal(LyricsState.Timed, rig.Model.State);
        Assert.Empty(rig.Online.Asked);
    }

    [Fact]
    public void TheQuestionComesFirstAndAllowingAsksAtOnce()
    {
        using var rig = new Rig().Playing(S());
        rig.Online.Has(Plain());
        rig.Open();
        Assert.True(rig.Model.IsNotAllowed);
        Assert.Contains("Example service", rig.Model.Explanation, StringComparison.Ordinal);
        Assert.Empty(rig.Online.Asked);

        rig.Model.AllowCommand.Execute(null);

        Assert.True(rig.Repository.Current.Media.LyricsAllowed);
        Assert.Single(rig.Online.Asked);
        Assert.Equal(LyricsState.Untimed, rig.Model.State);
    }

    [Fact]
    public void NotNowClosesThePanelAndSendsNothing()
    {
        using var rig = new Rig().Playing(S()).Open();
        rig.Model.NotNowCommand.Execute(null);

        Assert.False(rig.Model.IsOpen);
        Assert.True(rig.Media.ShowsSession);
        Assert.False(rig.Repository.Current.Media.LyricsAllowed);
        Assert.Empty(rig.Online.Asked);
        rig.Open();
        Assert.True(rig.Model.IsNotAllowed);
    }

    [Fact]
    public void APermissionThatCannotBeSavedIsSaidAndNotUsed()
    {
        using var rig = new Rig().Playing(S()).Open();
        rig.Repository.FailSave = true;
        rig.Model.AllowCommand.Execute(null);

        Assert.Equal(Strings.Get("Lyrics.NotSaved"), rig.Model.ConsentError);
        Assert.True(rig.Model.IsNotAllowed);
        Assert.Empty(rig.Online.Asked);
    }

    [Fact]
    public void TakingThePermissionBackBringsTheQuestionBack()
    {
        using var rig = new Rig().Playing(S());
        rig.Allow(true);
        rig.Online.Has(Timed());
        rig.Open();
        Assert.True(rig.Model.IsTimed);

        rig.Allow(false);

        Assert.True(rig.Model.IsNotAllowed);
        Assert.Empty(rig.Model.Lines);
        Assert.Equal(-1, rig.Model.SungIndex);
        Assert.Null(rig.Timer.Pending);
        Assert.Single(rig.Online.Asked);
    }

    [Fact]
    public void AFailureOffersToTryAgain()
    {
        using var rig = new Rig().Playing(S());
        rig.Allow(true);
        rig.Online.Fails();
        rig.Open();
        Assert.True(rig.Model.IsFailed);
        rig.Player.Set(S(position: 31)); // the same song: not asked again by itself
        Assert.Single(rig.Online.Asked);

        rig.Online.Has(Timed());
        rig.Model.RetryCommand.Execute(null);
        Assert.True(rig.Model.IsTimed);
    }

    // ---- following the song --------------------------------------------------------------------------------------------

    [Fact]
    public void TheSungLineFollowsTheSongWithOneTimerPerLine()
    {
        using var rig = new Rig().Playing(S());
        rig.Local.Has(Timed());
        rig.Open();
        Assert.Equal(1, rig.Model.SungIndex);
        Assert.True(rig.Model.Lines[1].IsSung);
        Assert.Equal(TimeSpan.FromSeconds(10) - LyricsViewModel.Lead, rig.Timer.Delay);

        rig.Advance(9.8);
        rig.Timer.Fire();
        Assert.Equal(2, rig.Model.SungIndex);
        Assert.Equal([2], Enumerable.Range(0, 4).Where(i => rig.Model.Lines[i].IsSung));

        rig.Advance(20);
        rig.Timer.Fire();
        Assert.Equal(3, rig.Model.SungIndex);
        Assert.Null(rig.Timer.Pending); // nothing comes after the last line
    }

    [Fact]
    public void AMoveEndsWhenTheWordsBegin_AndIsShorterForQuickLines()
    {
        using var rig = new Rig().Playing(S(position: 9.8));
        rig.Local.Has(new SongLyrics([L(10), L(10.3), L(10.6), L(20)], IsTimed: true));
        rig.Open();
        Assert.Equal(0, rig.Model.SungIndex);
        Assert.Equal(180, rig.Model.MoveTime.TotalMilliseconds, 3);
        Assert.True(rig.Model.MoveTime <= LyricsViewModel.Lead);

        rig.Advance(0.6);
        rig.Timer.Fire();
        Assert.Equal(2, rig.Model.SungIndex); // never behind
        Assert.Equal(LyricsViewModel.Lead, rig.Model.MoveTime);

        static LyricLine L(double at) => new(TimeSpan.FromSeconds(at), "la");
    }

    [Fact]
    public void ASmallCorrectionOfThePositionDoesNotTakeALineBack_AJumpBackDoes()
    {
        using var rig = new Rig().Playing(S(position: 39.9));
        rig.Local.Has(Timed());
        rig.Open();
        Assert.Equal(2, rig.Model.SungIndex);
        rig.Player.Set(S(position: 39.2)); // the player says it a little differently
        Assert.Equal(2, rig.Model.SungIndex);
        rig.Player.Set(S(position: 35));
        Assert.Equal(1, rig.Model.SungIndex);
    }

    // ---- lyrics whose times are off (FE-64) ----------------------------------------------------------------------------

    [Fact]
    public void AShiftWorksAtOnceIsKeptForItsSongAndComesBackWithIt()
    {
        using var rig = new Rig().Playing(S(position: 39.4));
        rig.Local.Has(Timed());
        rig.Open();
        Assert.Equal(1, rig.Model.SungIndex);

        rig.Model.EarlierCommand.Execute(null);
        Assert.Equal(2, rig.Model.SungIndex); // the line at 40 comes at 39.5, with its lead
        Assert.Equal(60 - 39.4 - 0.5 - LyricsViewModel.Lead.TotalSeconds, rig.Timer.Delay!.Value.TotalSeconds, 3);
        rig.Model.LaterCommand.Execute(null);
        Assert.Equal(1, rig.Model.SungIndex); // and goes back at once, although that is a small step
        rig.Model.LaterCommand.Execute(null);
        Assert.Equal(TimeSpan.FromSeconds(-0.5), rig.Model.Shift);
        Assert.Equal(TimeSpan.FromSeconds(-0.5), rig.Shifts.Kept["Paper Boats"]);

        rig.Player.Set(S("Another"));
        Assert.Equal(TimeSpan.Zero, rig.Model.Shift);
        rig.Player.Set(S());
        Assert.Equal(TimeSpan.FromSeconds(-0.5), rig.Model.Shift);

        rig.Model.ResetShiftCommand.Execute(null);
        Assert.Equal(TimeSpan.Zero, rig.Shifts.Kept["Paper Boats"]);
        Assert.Equal(Strings.Get("Lyrics.ShiftNone"), rig.Model.ShiftText);
    }

    [Fact]
    public void AShiftHasALimitAndStillWorksWhenItCannotBeKept()
    {
        using var rig = new Rig().Playing(S());
        rig.Local.Has(Timed());
        rig.Shifts.Fails = true;
        rig.Open();
        for (var i = 0; i < 20; i++)
            rig.Model.EarlierCommand.Execute(null);
        Assert.Equal(LyricsShift.Limit, rig.Model.Shift);
        Assert.Contains("5", rig.Model.ShiftText, StringComparison.Ordinal);
    }

    [Fact]
    public void AShiftedLineSeeksToWhereItsWordsAre()
    {
        using var rig = new Rig().Playing(S());
        rig.Local.Has(Timed());
        rig.Open();
        for (var i = 0; i < 4; i++)
            rig.Model.LaterCommand.Execute(null);
        Assert.True(rig.Model.SeekTo(rig.Model.Lines[2]));
        Assert.Equal(42, Assert.Single(rig.Player.Seeks).TotalSeconds, 3);
        Assert.Equal(2, rig.Model.SungIndex);
    }

    [Fact]
    public void LyricsWithoutTimesCannotBeShifted()
    {
        using var rig = new Rig().Playing(S());
        rig.Local.Has(Plain());
        rig.Open();
        rig.Model.ToggleTimingCommand.Execute(null);
        rig.Model.EarlierCommand.Execute(null);
        Assert.False(rig.Model.IsTimingShown);
        Assert.Equal(TimeSpan.Zero, rig.Model.Shift);
        Assert.Empty(rig.Shifts.Kept);
    }

    [Fact]
    public void BeforeTheFirstLineNoneIsSung()
    {
        using var rig = new Rig().Playing(S(position: 2));
        rig.Local.Has(Timed());
        rig.Open();
        Assert.Equal(-1, rig.Model.SungIndex);
        Assert.NotNull(rig.Timer.Pending);
    }

    [Fact]
    public void NoTimerRunsWhilePausedClosedOrOffScreen()
    {
        using var rig = new Rig().Playing(S(status: MediaPlaybackStatus.Paused));
        rig.Local.Has(Timed());
        rig.Open();
        Assert.Equal(1, rig.Model.SungIndex);
        Assert.Null(rig.Timer.Pending);

        rig.Player.Set(S());
        Assert.NotNull(rig.Timer.Pending);
        rig.Model.SetOnScreen(false);
        Assert.Null(rig.Timer.Pending);

        rig.Advance(15);
        rig.Model.SetOnScreen(true);
        Assert.Equal(2, rig.Model.SungIndex); // it catches up
        rig.Model.ToggleCommand.Execute(null);
        Assert.Null(rig.Timer.Pending);
        Assert.Equal(1, rig.Asked);
    }

    [Fact]
    public void ADragMovesTheSungLineAndTheReleaseKeepsIt()
    {
        using var rig = new Rig().Playing(S());
        rig.Local.Has(Timed());
        rig.Open();

        rig.Media.IsScrubbing = true;
        rig.Media.SeekValue = 0.06; // 12 seconds
        Assert.Equal(0, rig.Model.SungIndex);
        Assert.Null(rig.Timer.Pending); // the hand holds it still

        rig.Media.IsScrubbing = false;
        Assert.Equal(0, rig.Model.SungIndex);
        Assert.NotNull(rig.Timer.Pending);
        Assert.Single(rig.Player.Seeks);
    }

    [Fact]
    public void ALineSeeksToItsMoment()
    {
        using var rig = new Rig().Playing(S());
        rig.Local.Has(Timed());
        rig.Open();

        Assert.True(rig.Model.SeekTo(rig.Model.Lines[3]));

        Assert.Equal(60, Assert.Single(rig.Player.Seeks).TotalSeconds, 3);
        Assert.Equal(3, rig.Model.SungIndex);
    }

    [Fact]
    public void ALineDoesNothingWhenThePlayerCannotSeekOrTheLinesHaveNoTimes()
    {
        using var rig = new Rig().Playing(S(seek: false));
        rig.Local.Has(Timed());
        rig.Open();
        Assert.False(rig.Model.SeekTo(rig.Model.Lines[3]));

        rig.Local.Has(Plain());
        rig.Player.Set(S("Another"));
        Assert.False(rig.Model.SeekTo(rig.Model.Lines[1]));
        Assert.Empty(rig.Player.Seeks);
    }

    [Fact]
    public void AfterDisposeItListensToNobody()
    {
        using var rig = new Rig().Playing(S()).Open();
        var asked = rig.Asked;
        rig.Model.Dispose();
        rig.Model.Dispose();
        rig.Player.Set(S("Another"));
        rig.Model.SetOnScreen(false);
        rig.Model.SetOnScreen(true);
        Assert.Equal(asked, rig.Asked);
    }

    // ---- on screen or not ----------------------------------------------------------------------------------------------

    [Fact]
    public void OnlyTheOpenIslandOnItsMediaPageCounts()
    {
        using var rig = new Rig().Playing(S());
        rig.Model.SetOnScreen(false);
        rig.Local.Has(Timed());
        rig.Open();
        var island = new IslandViewModel();
        var navigation = new PageNavigationViewModel(["System", "Media", "Pomodoro", "Converter", "Notes", "Usage"]);
        using (new LyricsLifetime(island, navigation, rig.Model))
        {
            navigation.GoTo(IslandPage.Media);
            Assert.Equal(0, rig.Asked); // closed

            Assert.True(island.OpenCard(IslandActivity.MediaPlaying));
            Assert.True(island.CompleteExpansion());
            Assert.Equal(0, rig.Asked); // the small card

            Assert.True(island.ShowPages());
            Assert.Equal(1, rig.Asked);
            Assert.NotNull(rig.Timer.Pending);

            navigation.GoTo(IslandPage.Notes);
            Assert.Null(rig.Timer.Pending);
            navigation.GoTo(IslandPage.Media);
            Assert.NotNull(rig.Timer.Pending);
        }

        Assert.Null(rig.Timer.Pending);
    }

    // ---- the panel -----------------------------------------------------------------------------------------------------

    private sealed class Panel : IDisposable
    {
        public Panel(double width = 380, double height = 250)
        {
            var dispatcher = Dispatcher.CurrentDispatcher;
            Rig = new Rig(work =>
            {
                if (dispatcher.CheckAccess())
                    work();
                else
                    dispatcher.BeginInvoke(work);
            });
            Page = new MediaPage { DataContext = Rig.Media };
            Window = new Window { Width = width, Height = height, Content = Page, WindowStyle = WindowStyle.None, ShowActivated = false, ShowInTaskbar = false };
            foreach (var file in new[] { "Colors.Dark.xaml", "Typography.xaml", "Spacing.xaml", "Components.xaml" })
                Window.Resources.MergedDictionaries.Add(Load("Themes", file));
            Window.Resources.MergedDictionaries.Add(Load("Controls", "ControlStyles.xaml"));
            Motion.SetReduceMotion(Window, true);
            Window.Show();
        }

        public Rig Rig { get; }

        public MediaPage Page { get; }

        public Window Window { get; }

        public LyricsView View => (LyricsView)Page.FindName("LyricsPanel");

        public ListBox List => Part<ListBox>("LineList");

        public T Part<T>(string name)
            where T : class => (T)View.FindName(name);

        public void Settle()
        {
            for (var i = 0; i < 3; i++)
                Window.Dispatcher.Invoke(DispatcherPriority.ContextIdle, new Action(() => { }));
            Window.UpdateLayout();
        }

        public ListBoxItem Item(int index) => (ListBoxItem)List.ItemContainerGenerator.ContainerFromIndex(index);

        public double MiddleOf(int index) => Item(index).TranslatePoint(new Point(0, Item(index).ActualHeight / 2), List).Y;

        public void Dispose()
        {
            Rig.Dispose();
            Window.Close();
        }

        private static ResourceDictionary Load(string folder, string file)
        {
            var text = File.ReadAllText(Path.Combine(ThemeTokenTests.DesktopDirectory, folder, file))
                .Replace("\"clr-namespace:Lunar.Desktop.Controls\"", "\"clr-namespace:Lunar.Desktop.Controls;assembly=Lunar.Desktop\"", StringComparison.Ordinal)
                .Replace("\"clr-namespace:Lunar.Desktop.Shell\"", "\"clr-namespace:Lunar.Desktop.Shell;assembly=Lunar.Desktop\"", StringComparison.Ordinal);
            return (ResourceDictionary)XamlReader.Parse(text);
        }
    }

    [Fact]
    public void TheButtonSwapsThePageForTheLyricsAndBack() => Look.RunOnSta(() =>
    {
        using var panel = new Panel();
        panel.Rig.Local.Has(Timed());
        panel.Rig.Playing(S());
        panel.Settle();
        var button = (IconButton)panel.Page.FindName("LyricsButton");
        var session = (Grid)panel.Page.FindName("SessionFace");
        var close = panel.Part<IconButton>("CloseButton");
        Assert.True(button.IsVisible);
        Assert.False(panel.View.IsVisible);
        Assert.Equal(Strings.Get("Lyrics.Name"), AutomationProperties.GetName(button));
        Assert.Equal(Strings.Get("Lyrics.Hidden"), AutomationProperties.GetItemStatus(button));

        button.Command.Execute(null);
        panel.Settle();
        Assert.False(session.IsVisible);
        Assert.True(panel.List.IsVisible);
        Assert.True(panel.Part<IconButton>("PlayPauseButton").IsEnabled);
        Assert.Equal(Strings.Get("Lyrics.Name"), AutomationProperties.GetName(close));
        Assert.Equal(Strings.Get("Lyrics.Shown"), AutomationProperties.GetItemStatus(close));

        close.Command.Execute(null);
        panel.Settle();
        Assert.True(session.IsVisible);
        Assert.False(panel.View.IsVisible);
    });

    [Fact]
    public void WithoutASessionThePanelGivesWayToTheExplanation() => Look.RunOnSta(() =>
    {
        using var panel = new Panel();
        panel.Rig.Playing(S()).Open();
        panel.Rig.Player.Set();
        panel.Settle();
        Assert.False(panel.View.IsVisible);
        Assert.True(((StackPanel)panel.Page.FindName("NoSessionFace")).IsVisible);
    });

    [Fact]
    public void TheSungLineIsBrightAndInTheMiddle() => Look.RunOnSta(() =>
    {
        using var panel = new Panel();
        panel.Rig.Local.Has(Timed(10));
        panel.Rig.Playing(S(position: 101)).Open();
        panel.Settle();
        Assert.Equal(5, panel.Rig.Model.SungIndex);
        Assert.InRange(panel.MiddleOf(5), (panel.List.ActualHeight / 2) - 2, (panel.List.ActualHeight / 2) + 2);
        Assert.Same(panel.View.FindResource("Lunar.Brush.TextPrimary"), Words(panel.Item(5)).Foreground);
        Assert.Same(panel.View.FindResource("Lunar.Brush.TextSecondary"), Words(panel.Item(4)).Foreground);

        // The first and the last line get there too.
        foreach (var (position, index) in new[] { (11.0, 0), (199.0, 9) })
        {
            panel.Rig.Player.Set(S(position: position));
            panel.Settle();
            Assert.Equal(index, panel.Rig.Model.SungIndex);
            Assert.InRange(panel.MiddleOf(index), (panel.List.ActualHeight / 2) - 4, (panel.List.ActualHeight / 2) + 4);
        }
    });

    [Fact]
    public void AClickOrEnterOnALineSeeksThere() => Look.RunOnSta(() =>
    {
        using var panel = new Panel();
        panel.Rig.Local.Has(Timed());
        panel.Rig.Playing(S()).Open();
        panel.Settle();

        panel.Item(3).RaiseEvent(new MouseButtonEventArgs(Mouse.PrimaryDevice, 0, MouseButton.Left) { RoutedEvent = UIElement.PreviewMouseLeftButtonUpEvent });
        panel.Settle();
        Assert.Equal(3, panel.Rig.Model.SungIndex);

        var enter = new KeyEventArgs(Keyboard.PrimaryDevice, PresentationSource.FromVisual(panel.Window)!, 0, Key.Enter) { RoutedEvent = Keyboard.KeyDownEvent };
        panel.Item(0).RaiseEvent(enter);
        panel.Settle();
        Assert.True(enter.Handled);
        Assert.Equal([60.0, 10.0], panel.Rig.Player.Seeks.Select(s => Math.Round(s.TotalSeconds, 3)));
        Assert.Equal(0, panel.Rig.Model.SungIndex);
    });

    [Fact]
    public void EveryStateShowsItsOwnFaceWithNamedButtonsAndFits() => Look.RunOnSta(() =>
    {
        using var panel = new Panel();
        panel.Rig.Playing(S()).Open();
        panel.Settle();
        Check("QuestionFace");
        Assert.Equal(0, ((ScrollViewer)panel.View.FindName("QuestionFace")).ScrollableHeight); // the whole question is seen

        panel.Rig.Online.Fails();
        panel.Rig.Allow(true);
        panel.Settle();
        Check("FailedFace");

        panel.Rig.Online.Has(null);
        panel.Rig.Model.RetryCommand.Execute(null);
        panel.Settle();
        Check("NoneFoundText");

        panel.Rig.Online.Reply = _ => new TaskCompletionSource<Result<SongLyrics?>>().Task;
        panel.Rig.Player.Set(S("Slow"));
        panel.Settle();
        Check("LoadingFace");

        void Check(string shown)
        {
            foreach (var name in new[] { "QuestionFace", "FailedFace", "NoneFoundText", "LoadingFace", "LineList" })
                Assert.Equal(name == shown, ((FrameworkElement)panel.View.FindName(name)).IsVisible);
            AutomationAudit.AssertAccessible(panel.View);
            var face = (FrameworkElement)panel.View.FindName(shown);
            var place = face.TransformToAncestor(panel.Page).TransformBounds(new Rect(face.RenderSize));
            Assert.True(place.Bottom <= panel.Page.ActualHeight + 0.5 && place.Right <= panel.Page.ActualWidth - 39.5, shown + " does not fit: " + place);
        }
    });

    [Fact]
    public void TheLinesAreOneTabStopWithNamesAndAPauseHasWords() => Look.RunOnSta(() =>
    {
        using var panel = new Panel();
        panel.Rig.Local.Has(new SongLyrics([new LyricLine(TimeSpan.FromSeconds(1), "Invented words"), new LyricLine(TimeSpan.FromSeconds(5), string.Empty)], true));
        panel.Rig.Playing(S()).Open();
        panel.Settle();

        Assert.Equal(KeyboardNavigationMode.Once, KeyboardNavigation.GetTabNavigation(panel.List));
        Assert.Equal(0, panel.List.SelectedIndex);
        Assert.Equal("Invented words", AutomationProperties.GetName(panel.Item(0)));
        Assert.Equal(Strings.Get("Lyrics.Pause"), AutomationProperties.GetName(panel.Item(1)));
        Assert.Equal("♪", Words(panel.Item(1)).Text);
        Assert.All(new[] { 0, 1 }, i => Assert.Equal(AutomationLiveSetting.Off, AutomationProperties.GetLiveSetting(panel.Item(i))));
    });

    [Fact]
    public void TheTimingButtonsAreNamedFitAndFollowTheLyrics() => Look.RunOnSta(() =>
    {
        using var panel = new Panel();
        panel.Rig.Local.Has(Timed(10));
        panel.Rig.Playing(S(position: 101)).Open();
        panel.Settle();
        var toggle = panel.Part<IconButton>("TimingButton");
        var row = panel.Part<Grid>("TimingRow");
        Assert.True(toggle.IsVisible);
        Assert.False(row.IsVisible);
        Assert.Equal(Strings.Get("Lyrics.Hidden"), AutomationProperties.GetItemStatus(toggle));

        toggle.Command.Execute(null);
        panel.Settle();
        Assert.True(row.IsVisible);
        Assert.Equal(Strings.Get("Lyrics.Shown"), AutomationProperties.GetItemStatus(toggle));
        Assert.Equal(Strings.Get("Lyrics.EarlierName"), AutomationProperties.GetName(panel.Part<Button>("EarlierButton")));
        Assert.False(panel.Part<IconButton>("ResetShiftButton").IsVisible);

        panel.Part<Button>("LaterButton").RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
        panel.Rig.Model.LaterCommand.Execute(null);
        panel.Settle();
        Assert.True(panel.Part<IconButton>("ResetShiftButton").IsVisible);
        Assert.InRange(panel.MiddleOf(5), (panel.List.ActualHeight / 2) - 2, (panel.List.ActualHeight / 2) + 2); // still in the middle
        AutomationAudit.AssertAccessible(panel.View);
        var words = panel.Part<TextBlock>("ShiftText");
        Assert.True(words.ActualWidth >= words.DesiredSize.Width - 0.5, "the words are cut");
        foreach (var part in new FrameworkElement[] { panel.Part<Button>("EarlierButton"), panel.Part<IconButton>("ResetShiftButton"), panel.Part<Button>("LaterButton") })
            Assert.True(part.TransformToAncestor(panel.Page).TransformBounds(new Rect(part.RenderSize)).Right <= panel.Page.ActualWidth - 39.5, part.Name);

        panel.Rig.Local.Has(Plain());
        panel.Rig.Player.Set(S("Another"));
        panel.Settle();
        Assert.False(toggle.IsVisible);
        Assert.False(row.IsVisible);
    });

    [Fact]
    public void LinesWithoutTimesAreAllBrightAndStartAtTheTop() => Look.RunOnSta(() =>
    {
        using var panel = new Panel();
        panel.Rig.Local.Has(Plain(40));
        panel.Rig.Playing(S()).Open();
        panel.Settle();
        Assert.Equal(new Thickness(0), panel.List.Padding);
        Assert.InRange(panel.MiddleOf(0), 0, 30);
        Assert.Same(panel.View.FindResource("Lunar.Brush.TextPrimary"), Words(panel.Item(7)).Foreground);
        Assert.Null(panel.Rig.Timer.Pending);
    });

    private static TextBlock Words(ListBoxItem item) => (TextBlock)item.Template.FindName("Words", item);

    // ---- pictures for a person to look at ------------------------------------------------------------------------------

    [Fact]
    public void RendersThePanelInBothStylesForReview()
    {
        var folder = Environment.GetEnvironmentVariable("LUNAR_SHOTS");
        if (string.IsNullOrEmpty(folder))
            Assert.Skip("Renders PNGs for a person to look at; set LUNAR_SHOTS to a folder to run it.");
        Look.RunOnSta(() =>
        {
            foreach (var style in new[] { IslandStyle.Pill, IslandStyle.Notch })
                Render(folder, style);
        });
    }

    private static void Render(string folder, IslandStyle style)
    {
        using var rig = new Look.Rig();
        rig.UseStyle(style);
        rig.Play(Look.Song(Color.FromRgb(40, 90, 220), "Paper Boats"));
        var local = new Source();
        var online = new Source();
        using var service = new LyricsService(local, online, rig.Settings);
        using var model = new LyricsViewModel(rig.MediaPage, service, "LRCLIB (lrclib.net)", rig.Post);
        rig.MediaPage.UseLyrics(model);
        using var lifetime = new LyricsLifetime(rig.Island, rig.Navigation, model);
        rig.Navigation.GoTo(IslandPage.Media);
        rig.Open(true);
        Shot("closed");

        model.ToggleCommand.Execute(null);
        Shot("question");
        local.Has(Timed(12));
        model.RetryCommand.Execute(null);
        Shot("timed");
        model.ToggleTimingCommand.Execute(null);
        model.EarlierCommand.Execute(null);
        Shot("timing");
        service.Forget();
        local.Has(Plain(20));
        model.RetryCommand.Execute(null);
        Shot("untimed");

        void Shot(string name)
        {
            var until = DateTime.UtcNow.AddMilliseconds(600);
            Look.Pump(() => DateTime.UtcNow > until);
            rig.Settle();
            var bitmap = new RenderTargetBitmap((int)Math.Ceiling(rig.Window.ActualWidth * 2), (int)Math.Ceiling(rig.Window.ActualHeight * 2), 192, 192, PixelFormats.Pbgra32);
            bitmap.Render(rig.PillBorder);
            var encoder = new PngBitmapEncoder();
            encoder.Frames.Add(BitmapFrame.Create(bitmap));
            Directory.CreateDirectory(folder);
            using var file = File.Create(Path.Combine(folder, $"lyrics-{style}-{name}.png"));
            encoder.Save(file);
        }
    }
}
