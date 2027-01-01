using System.Net;
using System.Text;
using System.Text.Json;
using Lunar.Application.Abstractions.Diagnostics;
using Lunar.Application.Lyrics;
using Lunar.Domain.Shared;
using Lunar.Infrastructure.Lyrics;
using Xunit;

namespace Lunar.Infrastructure.Tests.Lyrics;

// BE-64, ADR-0046: the lyrics service against made-up replies in the shape of the real one (seen on 2027-01-01). The words are invented. The real
// request is TheRealServiceKnowsANurseryRhyme, skipped unless LUNAR_REAL_LYRICS=1.
public sealed class LrclibLyricsSourceTests
{
    private static readonly LyricsQuery Song = new("Paper Moon Café", "The Examples", "First Album", TimeSpan.FromSeconds(200));

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private sealed class Handler(Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> respond) : HttpMessageHandler
    {
        public List<HttpRequestMessage> Requests { get; } = [];

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Requests.Add(request);
            return await respond(request, cancellationToken);
        }
    }

    private sealed class RecordingLog : IDiagnosticLog
    {
        public List<DiagnosticEvent> Events { get; } = [];

        public void Write(DiagnosticEvent diagnosticEvent) => Events.Add(diagnosticEvent);
    }

    private static object Answer(string? synced = "[00:01.00]one\n[00:02.00]two", string? plain = "one\ntwo", double duration = 200, string artist = "The Examples", string title = "Paper Moon Cafe") =>
        new { id = 1, trackName = title, artistName = artist, albumName = "First Album", duration, instrumental = false, plainLyrics = plain, syncedLyrics = synced };

    private static Handler Replies(params object[] answers) => new((_, _) => Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
    {
        Content = new StringContent(JsonSerializer.Serialize(answers), Encoding.UTF8, "application/json")
    }));

    private static LrclibLyricsSource Source(Handler handler, RecordingLog? log = null, TimeSpan? timeout = null) =>
        new(handler, log, TimeProvider.System, timeout ?? TimeSpan.FromSeconds(15));

    [Fact]
    public async Task OnlyTheTitleAndTheArtistAreSent()
    {
        var handler = Replies(Answer());
        using var source = Source(handler);

        await source.FindAsync(Song, Ct);

        var request = Assert.Single(handler.Requests);
        Assert.Equal(HttpMethod.Get, request.Method);
        Assert.Equal("https://lrclib.net/api/search?track_name=Paper%20Moon%20Caf%C3%A9&artist_name=The%20Examples", request.RequestUri!.AbsoluteUri);
        Assert.Equal("Lunar", request.Headers.UserAgent.ToString());
        Assert.Null(request.Content);
    }

    [Fact]
    public async Task TimedLyricsOfTheSameRecordingWin()
    {
        using var source = Source(Replies(Answer(synced: null, plain: "plain words"), Answer(duration: 260, synced: "[00:09.00]wrong"), Answer(duration: 202)));

        var found = (await source.FindAsync(Song, Ct)).Value;

        Assert.True(found!.IsTimed);
        Assert.Equal(["one", "two"], found.Lines.Select(l => l.Text));
        Assert.Equal(TimeSpan.FromSeconds(2), found.Lines[1].At);
    }

    [Theory]
    [InlineData(260)]
    [InlineData(100)]
    public async Task AnotherVersionGivesItsWordsWithoutTimes(double duration)
    {
        using var source = Source(Replies(Answer(duration: duration)));

        var found = (await source.FindAsync(Song, Ct)).Value;

        Assert.False(found!.IsTimed);
        Assert.Equal(["one", "two"], found.Lines.Select(l => l.Text));
    }

    [Fact]
    public async Task AnUnknownLengthNeverGivesTimes()
    {
        using var source = Source(Replies(Answer()));

        Assert.False((await source.FindAsync(Song with { Duration = null }, Ct)).Value!.IsTimed);
    }

    [Fact]
    public async Task AnotherArtistOrAnotherSongIsNotUsed()
    {
        using var source = Source(Replies(Answer(artist: "Somebody Else"), Answer(title: "A Different Song"), Answer(synced: null, plain: null)));

        var found = await source.FindAsync(Song, Ct);

        Assert.True(found.IsSuccess);
        Assert.Null(found.Value);
    }

    [Theory]
    [InlineData("", "The Examples")]
    [InlineData("Paper Moon", " ")]
    public async Task WithoutATitleOrAnArtistNothingIsAsked(string title, string artist)
    {
        var handler = Replies(Answer());
        using var source = Source(handler);

        Assert.Null((await source.FindAsync(new LyricsQuery(title, artist, null, null), Ct)).Value);
        Assert.Empty(handler.Requests);
    }

    [Theory]
    [InlineData(HttpStatusCode.TooManyRequests)]
    [InlineData(HttpStatusCode.InternalServerError)]
    [InlineData(HttpStatusCode.Redirect)]
    public async Task ARefusalIsRetryable(HttpStatusCode status)
    {
        using var source = Source(new Handler((_, _) => Task.FromResult(new HttpResponseMessage(status))));

        var found = await source.FindAsync(Song, Ct);

        Assert.Equal(ErrorCode.DeviceUnavailable, found.Error!.Code);
        Assert.True(found.Error.Retryable);
    }

    [Theory]
    [InlineData("not json")]
    [InlineData("{}")]
    public async Task AnUnusableReplyIsSaid(string body)
    {
        using var source = Source(new Handler((_, _) => Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(body) })));

        Assert.Equal(ErrorCode.InvalidInput, (await source.FindAsync(Song, Ct)).Error!.Code);
    }

    [Fact]
    public async Task AReplyThatIsTooLargeIsNotRead()
    {
        using var source = Source(new Handler((_, _) => Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(new byte[(2 * 1024 * 1024) + 1]) })));

        Assert.Equal(ErrorCode.InvalidInput, (await source.FindAsync(Song, Ct)).Error!.Code);
    }

    [Fact]
    public async Task OfflineSlowAndCancelledAreToldApart()
    {
        using var offline = Source(new Handler((_, _) => throw new HttpRequestException("no network")));
        Assert.Equal(ErrorCode.DeviceUnavailable, (await offline.FindAsync(Song, Ct)).Error!.Code);

        var never = new Handler(async (_, ct) =>
        {
            await Task.Delay(Timeout.Infinite, ct);
            throw new InvalidOperationException();
        });
        using var slow = Source(never, timeout: TimeSpan.FromMilliseconds(50));
        Assert.Equal(ErrorCode.Timeout, (await slow.FindAsync(Song, Ct)).Error!.Code);

        using var stop = CancellationTokenSource.CreateLinkedTokenSource(Ct);
        using var patient = Source(never);
        var running = patient.FindAsync(Song, stop.Token);
        await stop.CancelAsync();
        Assert.Equal(ErrorCode.Cancelled, (await running).Error!.Code);
    }

    [Fact]
    public async Task TheLogNeverNamesTheTrack()
    {
        var log = new RecordingLog();
        using var source = Source(new Handler((_, _) => throw new HttpRequestException("lrclib.net Paper Moon")), log);

        await source.FindAsync(Song, Ct);

        var line = Assert.Single(log.Events).ToString();
        Assert.DoesNotContain("Paper", line, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("Examples", line, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task TheRealServiceKnowsANurseryRhyme()
    {
        if (Environment.GetEnvironmentVariable("LUNAR_REAL_LYRICS") != "1")
            Assert.Skip("Set LUNAR_REAL_LYRICS=1 to ask lrclib.net for a nursery rhyme.");
        using var source = new LrclibLyricsSource();

        var found = await source.FindAsync(new LyricsQuery("Twinkle Twinkle Little Star", "Super Simple Songs", null, null), Ct);

        Assert.True(found.IsSuccess, found.Error?.Code.ToString());
        TestContext.Current.TestOutputHelper?.WriteLine($"found={found.Value is not null} lines={found.Value?.Lines.Count}");
    }
}
