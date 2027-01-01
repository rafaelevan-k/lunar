using Lunar.Application.Abstractions.Diagnostics;
using Lunar.Application.Abstractions.Media;
using Lunar.Application.Abstractions.Settings;
using Lunar.Application.Lyrics;
using Lunar.Application.Settings;
using Lunar.Application.Settings.Models;
using Lunar.Domain.Shared;
using Xunit;

namespace Lunar.Application.Tests.Lyrics;

// ADR-0046: this PC first, the internet only with permission, one lookup at a time. Every lyric here is invented.
public sealed class LyricsServiceTests : IDisposable
{
    private sealed class Repository : ISettingsRepository
    {
        public Task<Result<SettingsLoadResult>> LoadAsync(CancellationToken cancellationToken) =>
            Task.FromResult(Result.Success(new SettingsLoadResult(LunarSettings.Defaults, SettingsRecovery.None)));

        public Task<Result> SaveAsync(LunarSettings settings, CancellationToken cancellationToken) => Task.FromResult(Result.Success());
    }

    private sealed class Source : ILyricsSource
    {
        public Func<LyricsQuery, CancellationToken, Task<Result<SongLyrics?>>> Reply { get; set; } = (_, _) => Task.FromResult(Result.Success<SongLyrics?>(null));

        public List<LyricsQuery> Asked { get; } = [];

        public Task<Result<SongLyrics?>> FindAsync(LyricsQuery query, CancellationToken ct)
        {
            Asked.Add(query);
            return Reply(query, ct);
        }

        public void Has(SongLyrics song) => Reply = (_, _) => Task.FromResult(Result.Success<SongLyrics?>(song));

        public void Fails(ErrorCode code) => Reply = (_, _) => Task.FromResult(Result.Failure<SongLyrics?>(new OperationError(code, "No.")));

        /// <summary>Answers only when the lookup is cancelled.</summary>
        public void Hangs() => Reply = async (_, ct) =>
        {
            await Task.Delay(Timeout.Infinite, ct);
            return Result.Success<SongLyrics?>(null);
        };
    }

    private sealed class RecordingLog : IDiagnosticLog
    {
        public List<DiagnosticEvent> Events { get; } = [];

        public void Write(DiagnosticEvent diagnosticEvent) => Events.Add(diagnosticEvent);
    }

    private static readonly SongLyrics Here = new([new LyricLine(TimeSpan.Zero, "from this PC")], false);

    private static readonly SongLyrics There = new([new LyricLine(TimeSpan.Zero, "from the internet")], false);

    private readonly Source _local = new();
    private readonly Source _online = new();
    private readonly RecordingLog _log = new();
    private readonly SettingsService _settings = new(new Repository());
    private readonly LyricsService _service;

    public LyricsServiceTests() => _service = new LyricsService(_local, _online, _settings, _log);

    public void Dispose()
    {
        _service.Dispose();
        _settings.Dispose();
    }

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static LyricsQuery Q(string title = "Paper Boats") => new(title, "Nobody", null, TimeSpan.FromSeconds(200));

    private async Task Allow(bool allowed) =>
        Assert.True((await _settings.UpdateAsync(s => s with { Media = s.Media with { LyricsAllowed = allowed } }, Ct)).IsSuccess);

    private async Task<LyricsAnswer> Find(string title = "Paper Boats")
    {
        var result = await _service.FindAsync(Q(title), Ct);
        Assert.True(result.IsSuccess);
        return result.Value;
    }

    [Fact]
    public async Task LyricsOnThisPcNeedNoPermissionAndAskNobodyElse()
    {
        _local.Has(Here);

        Assert.Equal(new LyricsAnswer(LyricsOutcome.Found, Here), await Find());
        await Allow(true);
        Assert.Same(Here, (await Find("Another")).Lyrics);
        Assert.Empty(_online.Asked);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task WithoutPermissionTheInternetIsNeverAsked(bool localFails)
    {
        _online.Has(There);
        if (localFails)
            _local.Fails(ErrorCode.IoFailure);

        Assert.Equal(new LyricsAnswer(LyricsOutcome.NotAllowed, null), await Find());
        Assert.Equal(new LyricsAnswer(LyricsOutcome.NotAllowed, null), await Find());
        Assert.Empty(_online.Asked);
        Assert.Equal(2, _local.Asked.Count); // not kept: a file may have been added meanwhile
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task WithPermissionTheInternetIsAskedOnceWhenThisPcHasNone(bool localFails)
    {
        await Allow(true);
        _online.Has(There);
        if (localFails)
            _local.Fails(ErrorCode.IoFailure);

        Assert.Same(There, (await Find()).Lyrics);
        Assert.Same(There, (await Find()).Lyrics);
        Assert.Equal([Q()], _online.Asked);
    }

    [Fact]
    public async Task ASongNobodyHasIsAskedForOnlyOnce()
    {
        await Allow(true);
        _online.Has(new SongLyrics([], true)); // lyrics without a line are none

        Assert.Equal(new LyricsAnswer(LyricsOutcome.NoneFound, null), await Find());
        Assert.Equal(new LyricsAnswer(LyricsOutcome.NoneFound, null), await Find());
        Assert.Single(_online.Asked);
    }

    [Fact]
    public async Task AFailureIsReportedAndNotKept()
    {
        await Allow(true);
        _online.Fails(ErrorCode.DeviceUnavailable);
        Assert.Equal(ErrorCode.DeviceUnavailable, (await _service.FindAsync(Q(), Ct)).Error?.Code);

        _online.Has(There);
        Assert.Same(There, (await Find()).Lyrics);
    }

    [Fact]
    public async Task AFaultBecomesAFailureAndTheLogSaysNothingAboutTheSong()
    {
        await Allow(true);
        _online.Reply = (_, _) => throw new InvalidOperationException("Paper Boats");

        Assert.Equal(ErrorCode.Unexpected, (await _service.FindAsync(Q(), Ct)).Error?.Code);
        var entry = Assert.Single(_log.Events);
        Assert.Equal(typeof(InvalidOperationException), entry.ExceptionType);
        Assert.DoesNotContain("Paper Boats", entry.ToString(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task OnlyTheLastTwentyAnswersAreKept()
    {
        _local.Has(Here);
        for (var i = 0; i <= LyricsService.MaxKept; i++)
            await Find("Song " + i);
        var asked = _local.Asked.Count;

        await Find("Song " + LyricsService.MaxKept);
        await Find("Song 1");
        Assert.Equal(asked, _local.Asked.Count);
        await Find("Song 0"); // the oldest made room
        Assert.Equal(asked + 1, _local.Asked.Count);
    }

    [Fact]
    public async Task ANewSongCancelsTheLookupBeforeIt()
    {
        _local.Hangs();
        var first = _service.FindAsync(Q("First"), Ct);
        Assert.False(first.IsCompleted);

        _local.Has(Here);
        Assert.Same(Here, (await Find("Second")).Lyrics);
        Assert.True((await first).IsCancelled);
    }

    [Fact]
    public async Task ALookupCanBeCancelled()
    {
        _local.Hangs();
        var running = _service.FindAsync(Q(), Ct);
        _service.Cancel();
        Assert.True((await running).IsCancelled);

        using var source = new CancellationTokenSource();
        running = _service.FindAsync(Q(), source.Token);
        await source.CancelAsync();
        Assert.True((await running).IsCancelled);
        Assert.True((await _service.FindAsync(Q(), source.Token)).IsCancelled);
        Assert.Empty(_online.Asked);
    }

    [Fact]
    public async Task AllowingIsRememberedAndSaidOnce()
    {
        var said = 0;
        _service.AllowedChanged += (_, _) => said++;

        Assert.False(_service.IsAllowed);
        Assert.True((await _service.AllowAsync(Ct)).IsSuccess);
        Assert.True((await _service.AllowAsync(Ct)).IsSuccess);
        Assert.True(_service.IsAllowed);
        Assert.Equal(1, said);
    }

    [Fact]
    public async Task TakingThePermissionBackDropsOnlyWhatCameFromTheInternet()
    {
        await Allow(true);
        _online.Has(There);
        await Find("Online");
        _local.Has(Here);
        await Find("Local");
        _local.Reply = (_, _) => Task.FromResult(Result.Success<SongLyrics?>(null));

        await Allow(false);

        Assert.Same(Here, (await Find("Local")).Lyrics);
        Assert.Equal(LyricsOutcome.NotAllowed, (await Find("Online")).Outcome);
        Assert.Single(_online.Asked);
    }

    [Fact]
    public async Task TakingThePermissionBackCancelsTheRunningQuestion()
    {
        await Allow(true);
        _online.Hangs();
        var running = _service.FindAsync(Q(), Ct);
        Assert.Single(_online.Asked);

        await Allow(false);

        Assert.True((await running).IsCancelled);
        Assert.Equal(LyricsOutcome.NotAllowed, (await Find()).Outcome);
    }

    [Fact]
    public async Task TakingThePermissionBackLetsALookupOnThisPcFinish()
    {
        await Allow(true);
        var answer = new TaskCompletionSource<Result<SongLyrics?>>();
        _local.Reply = (_, _) => answer.Task;
        var running = _service.FindAsync(Q(), Ct);

        await Allow(false);
        answer.SetResult(Result.Success<SongLyrics?>(Here));

        Assert.Same(Here, (await running).Value.Lyrics);
        Assert.Empty(_online.Asked);
    }

    [Fact]
    public async Task ForgetDropsEverythingAlsoWhatIsStillOnItsWay()
    {
        _local.Has(Here);
        await Find("Kept");
        var answer = new TaskCompletionSource<Result<SongLyrics?>>();
        _local.Reply = (_, _) => answer.Task;
        var running = _service.FindAsync(Q("On its way"), Ct);

        _service.Forget();
        answer.SetResult(Result.Success<SongLyrics?>(Here));
        await running;

        _local.Asked.Clear();
        await Find("Kept");
        await Find("On its way");
        Assert.Equal(["Kept", "On its way"], _local.Asked.Select(q => q.Title));
    }

    [Fact]
    public async Task AfterDisposeNothingIsAskedOrSaid()
    {
        var said = false;
        _service.AllowedChanged += (_, _) => said = true;
        _service.Dispose();
        _service.Dispose();

        await Allow(true);
        Assert.False(said);
        await Assert.ThrowsAsync<ObjectDisposedException>(() => _service.FindAsync(Q(), Ct));
        Assert.Empty(_local.Asked);
    }

    [Fact]
    public void EveryPartIsRequired()
    {
        Assert.Throws<ArgumentNullException>(() => new LyricsService(null!, _online, _settings));
        Assert.Throws<ArgumentNullException>(() => new LyricsService(_local, null!, _settings));
        Assert.Throws<ArgumentNullException>(() => new LyricsService(_local, _online, null!));
    }

    private sealed class Shifts : ILyricsShifts
    {
        public Result<TimeSpan> Kept { get; set; } = Result.Success(TimeSpan.Zero);

        public Task<Result<TimeSpan>> ReadShiftAsync(LyricsQuery query, CancellationToken ct) => Task.FromResult(Kept);

        public Task<Result> SaveShiftAsync(LyricsQuery query, TimeSpan shift, CancellationToken ct)
        {
            Kept = Result.Success(shift);
            return Task.FromResult(Result.Success());
        }
    }

    [Fact]
    public async Task AShiftIsKeptWithinItsLimitAndAnUnreadableOneIsNone()
    {
        Assert.Equal(TimeSpan.Zero, await _service.ShiftOfAsync(Q(), Ct)); // nowhere to keep one
        Assert.True((await _service.KeepShiftAsync(Q(), LyricsShift.Step, Ct)).IsSuccess);

        var shifts = new Shifts();
        using var service = new LyricsService(_local, _online, _settings, _log, shifts);
        await service.KeepShiftAsync(Q(), TimeSpan.FromSeconds(-90), Ct);
        Assert.Equal(-LyricsShift.Limit, await service.ShiftOfAsync(Q(), Ct));
        shifts.Kept = Result.Failure<TimeSpan>(new OperationError(ErrorCode.IoFailure, "No."));
        Assert.Equal(TimeSpan.Zero, await service.ShiftOfAsync(Q(), Ct));
    }
}
