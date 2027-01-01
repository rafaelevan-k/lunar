using Lunar.Application.Abstractions.Diagnostics;
using Lunar.Application.Notifications;
using Lunar.Domain.Shared;
using Lunar.Windows.Notifications;
using Xunit;

namespace Lunar.Windows.IntegrationTests.Notifications;

// BE-63: when the list is read, what counts as new and what is made of it, with a replaced Windows and a clock moved by hand.
public sealed class WindowsNotificationFeedTests : IDisposable
{
    private static readonly TimeSpan OneTick = WindowsNotificationFeed.Tick;

    private readonly Backend _windows = new();
    private readonly ManualTime _time = new();
    private readonly FakeLog _log = new();
    private readonly WindowsNotificationFeed _feed;
    private readonly List<AppNotification> _arrived = [];

    public WindowsNotificationFeedTests()
    {
        _feed = new WindowsNotificationFeed(_windows, _time, _log);
        _feed.Arrived += _arrived.Add;
    }

    public void Dispose() => _feed.Dispose();

    private async Task After(TimeSpan time)
    {
        _time.Advance(time);
        await _feed.Work;
    }

    private async Task Begin()
    {
        Assert.True(_feed.Start().IsSuccess);
        await After(TimeSpan.Zero);
    }

    [Fact]
    public async Task OnlyWhatComesAfterTheStartIsReportedOnceAndInOrder()
    {
        _windows.Add(1);
        await Begin();
        Assert.Empty(_arrived);

        _windows.Add(5, minute: 3);
        _windows.Add(4, minute: 2);
        await After(OneTick);
        Assert.Equal([4u, 5u], _arrived.Select(item => item.Id));

        _windows.Add(6, minute: 4);
        await After(OneTick);
        await After(WindowsNotificationFeed.SafetyPace);
        Assert.Equal([4u, 5u, 6u], _arrived.Select(item => item.Id));
    }

    [Fact]
    public async Task AnUnchangedNumberMeansNoLookExceptForSafety()
    {
        await Begin();
        Assert.Equal(1, _windows.Lists);

        for (var i = 0; i < 50; i++)
            await After(OneTick);
        Assert.Equal(1, _windows.Lists);

        await After(WindowsNotificationFeed.SafetyPace);
        Assert.Equal(2, _windows.Lists);
    }

    [Fact]
    public async Task ANumberAheadOfTheListGetsOneMoreLook()
    {
        await Begin();
        _windows.Stamp++;
        await After(OneTick);
        Assert.Equal(2, _windows.Lists);

        _windows.Add(1, changesStamp: false);
        await After(WindowsNotificationFeed.SecondLook);
        Assert.Equal(1u, Assert.Single(_arrived).Id);

        await After(WindowsNotificationFeed.SecondLook);
        Assert.Equal(3, _windows.Lists);
    }

    [Fact]
    public async Task WithoutTheNumberItLooksEveryThreeSeconds()
    {
        _windows.Stamp = null;
        await Begin();
        _windows.Add(1);
        await After(TimeSpan.FromSeconds(1));
        Assert.Equal(1, _windows.Lists);

        await After(TimeSpan.FromSeconds(2));
        Assert.Equal(2, _windows.Lists);
        Assert.Single(_arrived);
    }

    [Fact]
    public async Task WithoutPermissionItAsksWindowsOnceAndChecksAgainSlowly()
    {
        _windows.Access = NotificationAccess.Denied;
        await Begin();
        Assert.Equal(1, _windows.Requests);
        Assert.Equal(0, _windows.Lists);

        for (var i = 0; i < 20; i++)
            await After(OneTick);
        Assert.Equal(1, _windows.Checks);

        await After(WindowsNotificationFeed.AccessPace);
        Assert.Equal(2, _windows.Checks);
        Assert.Equal(1, _windows.Requests);
        var logged = Assert.Single(_log.Events);
        Assert.Equal("notifications.access.denied", logged.EventId);
        Assert.Equal(ErrorCode.AccessDenied, logged.Error);

        _windows.Add(1); // while it was not allowed
        _windows.Access = NotificationAccess.Allowed;
        await After(WindowsNotificationFeed.AccessPace);
        Assert.Empty(_arrived);
        _windows.Add(2, minute: 1);
        await After(OneTick);
        Assert.Equal(2u, Assert.Single(_arrived).Id);
    }

    [Fact]
    public async Task APermissionTakenAwayAndGivenBackDoesNotReplayTheList()
    {
        await Begin();
        _windows.Access = NotificationAccess.Denied;
        _windows.Add(1);
        await After(OneTick);
        await After(OneTick);
        _windows.Access = NotificationAccess.Allowed;
        await After(WindowsNotificationFeed.AccessPace);
        Assert.Empty(_arrived);

        _windows.Add(2, minute: 1);
        await After(OneTick);
        Assert.Equal(2u, Assert.Single(_arrived).Id);
    }

    [Fact]
    public async Task AFailedLookIsTriedAgainAtASlowerPaceAndLoggedOnce()
    {
        await Begin();
        _windows.ListFailure = new InvalidOperationException("private");
        _windows.Add(1);
        await After(OneTick);
        await After(OneTick);
        Assert.Equal(2, _windows.Lists);

        await After(WindowsNotificationFeed.FallbackPace);
        Assert.Equal(3, _windows.Lists);
        var logged = Assert.Single(_log.Events);
        Assert.Equal("notifications.read.failed", logged.EventId);
        Assert.DoesNotContain("private", logged.ToString(), StringComparison.Ordinal);

        _windows.ListFailure = null;
        await After(WindowsNotificationFeed.FallbackPace);
        Assert.Equal(1u, Assert.Single(_arrived).Id);
    }

    [Fact]
    public async Task OneEntryThatFailsDoesNotHoldBackTheOthers()
    {
        await Begin();
        _windows.Add(1, minute: 1, failure: new UnauthorizedAccessException());
        _windows.Add(2, minute: 2);
        await After(OneTick);
        await After(WindowsNotificationFeed.SafetyPace);

        Assert.Equal(2u, Assert.Single(_arrived).Id);
        Assert.Equal("notifications.entry.failed", Assert.Single(_log.Events).EventId);
    }

    [Fact]
    public async Task AHandlerThatThrowsIsLoggedWithoutTheText()
    {
        _feed.Arrived += item => throw new InvalidOperationException(item.Title);
        await Begin();
        _windows.Add(1);
        _windows.Add(2);
        await After(OneTick);

        Assert.Equal(2, _arrived.Count);
        Assert.All(_log.Events, e => Assert.DoesNotContain("Title", e.ToString(), StringComparison.Ordinal));
    }

    [Fact]
    public async Task ACrowdIsLimitedToTheNewest()
    {
        await Begin();
        for (uint id = 1; id <= 50; id++)
            _windows.Add(id);
        await After(OneTick);
        Assert.Equal(NotificationQueue.MaxCount, _arrived.Count);
        Assert.Equal(50u, _arrived[^1].Id);
    }

    [Fact]
    public async Task LooksNeverOverlap()
    {
        await Begin();
        var slow = new TaskCompletionSource();
        _windows.ListWait = slow.Task;
        _windows.Add(1);
        _time.Advance(OneTick);
        _time.Advance(TimeSpan.FromMinutes(1));
        Assert.Equal(2, _windows.Lists);

        slow.SetResult();
        await _feed.Work;
        Assert.Single(_arrived);
    }

    [Fact]
    public async Task AfterAStopNothingRunsOrIsRaised()
    {
        await Begin();
        Assert.True(_feed.Start().IsSuccess);
        Assert.Equal(1, _time.Running);

        var slow = new TaskCompletionSource();
        _windows.ListWait = slow.Task;
        _windows.Add(1);
        _time.Advance(OneTick);
        _feed.Stop();
        slow.SetResult();
        await _feed.Work;
        Assert.Empty(_arrived);
        Assert.Empty(_log.Events);
        Assert.Equal(0, _time.Running);

        await Begin(); // a new start has its own "already there"
        Assert.Empty(_arrived);
        _windows.Add(2, minute: 1);
        await After(OneTick);
        Assert.Equal(2u, Assert.Single(_arrived).Id);

        _feed.Dispose();
        Assert.Equal(0, _time.Running);
        Assert.Equal(ErrorCode.InvalidInput, _feed.Start().Error!.Code);
    }

    private static AppNotification? Item(NotificationContent? content) => WindowsNotificationFeed.ToItem(new Entry(1, default, content, null), content);

    [Fact]
    public void TheTextIsCleanedAndCut()
    {
        var item = Item(new NotificationContent("Chat.App", new string('n', 100), "Some\none", new string('b', 1000), [1, 2]))!;
        Assert.Equal(NotificationText.MaxName, item.AppName.Length);
        Assert.Equal("Some one", item.Title);
        Assert.Equal(NotificationText.MaxBody, item.Body.Length);
        Assert.Equal(new byte[] { 1, 2 }, item.Icon);
    }

    [Fact]
    public void WhatHasNothingToShowIsSkipped()
    {
        Assert.Null(Item(null));
        Assert.Null(Item(new NotificationContent("Chat.App", "Chat", " ", "\r\n", null)));
        Assert.NotNull(Item(new NotificationContent("Chat.App", "Chat", null, "Body only", null)));
    }

    [Fact]
    public void LunarsOwnAreSkipped()
    {
        Assert.Null(Item(new NotificationContent(@"{6D809377-6AF0-444B-8957-A3773F02200E}\Lunar\Lunar.Desktop.exe", "Lunar", "Title", null, null)));
        Assert.Null(Item(new NotificationContent(null, "Lunar", "Title", null, null)));
    }

    [Theory]
    [InlineData(null, "")]
    [InlineData("5319275A.WhatsAppDesktop_cv1g1gvanyjgm!App", "5319275A.WhatsAppDesktop")]
    [InlineData(@"{1AC14E77-02E7-4E5D-B744-2EB1AE5198B7}\WindowsPowerShell\v1.0\powershell.exe", "powershell")]
    public void AnAppWithoutANameIsNamedAfterItsId(string? appId, string expected) =>
        Assert.Equal(expected, Item(new NotificationContent(appId, null, "Title", null, null))!.AppName);

    [Fact]
    public void AnIconThatIsTooLargeIsLeftOut() =>
        Assert.Null(Item(new NotificationContent("Chat.App", "Chat", "Title", null, new byte[WinRtNotificationBackend.MaxIconBytes + 1]))!.Icon);

    private sealed class Entry(uint id, DateTimeOffset at, NotificationContent? content, Exception? failure) : INotificationEntry
    {
        public uint Id => id;

        public DateTimeOffset At => at;

        public Task<NotificationContent?> ReadAsync(CancellationToken ct) =>
            failure is null ? Task.FromResult(content) : Task.FromException<NotificationContent?>(failure);
    }

    private sealed class Backend : INotificationBackend
    {
        private readonly List<INotificationEntry> _entries = [];

        public uint? Stamp { get; set; } = 10;

        public NotificationAccess Access { get; set; } = NotificationAccess.Allowed;

        public Exception? ListFailure { get; set; }

        public Task ListWait { get; set; } = Task.CompletedTask;

        public int Lists { get; private set; }

        public int Checks { get; private set; }

        public int Requests { get; private set; }

        public void Add(uint id, int minute = 0, Exception? failure = null, bool changesStamp = true)
        {
            var at = new DateTimeOffset(2027, 1, 1, 9, minute, 0, TimeSpan.Zero);
            _entries.Add(new Entry(id, at, new NotificationContent("Chat.App", "Chat", "Title", "Body", null), failure));
            if (changesStamp)
                Stamp++; // stays null where Windows has none
        }

        public uint? ReadStamp() => Stamp;

        public NotificationAccess GetAccess()
        {
            Checks++;
            return Access;
        }

        public Task<NotificationAccess> RequestAccessAsync(CancellationToken ct)
        {
            Requests++;
            return Task.FromResult(Access);
        }

        public async Task<IReadOnlyList<INotificationEntry>> ListAsync(CancellationToken ct)
        {
            Lists++;
            await ListWait;
            if (ListFailure is not null)
                throw ListFailure;
            return [.. _entries];
        }
    }

    private sealed class FakeLog : IDiagnosticLog
    {
        public List<DiagnosticEvent> Events { get; } = [];

        public void Write(DiagnosticEvent diagnosticEvent) => Events.Add(diagnosticEvent);
    }

    /// <summary>A clock moved by hand; each move lets the running timers tick once, as a late timer does.</summary>
    private sealed class ManualTime : TimeProvider
    {
        private readonly List<Tick> _timers = [];
        private long _now;

        public int Running => _timers.Count(timer => !timer.IsDisposed);

        public override long TimestampFrequency => TimeSpan.TicksPerSecond;

        public override long GetTimestamp() => _now;

        public void Advance(TimeSpan by)
        {
            _now += by.Ticks;
            foreach (var timer in _timers.Where(timer => !timer.IsDisposed).ToList())
                timer.Fire();
        }

        public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period)
        {
            var timer = new Tick(callback, state);
            _timers.Add(timer);
            return timer;
        }

        private sealed class Tick(TimerCallback callback, object? state) : ITimer
        {
            public bool IsDisposed { get; private set; }

            public void Fire() => callback(state);

            public bool Change(TimeSpan dueTime, TimeSpan period) => true;

            public void Dispose() => IsDisposed = true;

            public ValueTask DisposeAsync()
            {
                IsDisposed = true;
                return ValueTask.CompletedTask;
            }
        }
    }
}
