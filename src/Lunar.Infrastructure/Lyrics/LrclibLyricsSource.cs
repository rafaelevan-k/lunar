using System.Globalization;
using System.Net;
using System.Text;
using System.Text.Json;
using Lunar.Application.Abstractions.Diagnostics;
using Lunar.Application.Abstractions.Media;
using Lunar.Application.Lyrics;
using Lunar.Domain.Shared;

namespace Lunar.Infrastructure.Lyrics;

/// <summary>
/// Looks up lyrics in LRCLIB, a free and open collection (ADR-0046). Used only after the user allowed it and only when this PC has none.
///
/// What it guarantees:
/// - One https GET to the one fixed address, no redirects, no cookies, no login. It sends the title and the artist and nothing else; the album and
///   the length stay here and only choose among the answers.
/// - A time limit (15 s) and a size limit on the reply (2 MB).
/// - Nothing found is null, not an error. A rate limit, a server error, no network or a slow reply are retryable failures.
/// - Logs carry only an event id and the kind of failure: never the address, the track or the lyrics.
/// Thread-safe.
/// </summary>
public sealed class LrclibLyricsSource : ILyricsSource, IDisposable
{
    public const string DefaultAddress = "https://lrclib.net/api/search";

    private const string Component = "Lyrics";
    private const long MaxReplyBytes = 2 * 1024 * 1024;
    private const int MaxValueLength = 200;
    private static readonly TimeSpan DefaultTimeout = TimeSpan.FromSeconds(15);

    /// <summary>Timed lyrics fit only the same recording: another length means another version, whose times are wrong.</summary>
    private const double SameRecordingSeconds = 3;

    private readonly HttpClient _client;
    private readonly string _address;
    private readonly IDiagnosticLog? _log;
    private readonly TimeProvider _time;
    private readonly TimeSpan _timeout;

    public LrclibLyricsSource(IDiagnosticLog? log = null)
        : this(handler: null, log, TimeProvider.System, DefaultTimeout)
    {
    }

    internal LrclibLyricsSource(HttpMessageHandler? handler, IDiagnosticLog? log, TimeProvider time, TimeSpan timeout)
    {
        ArgumentNullException.ThrowIfNull(time);
        _address = DefaultAddress;
        _log = log;
        _time = time;
        _timeout = timeout;
        _client = new HttpClient(handler ?? new SocketsHttpHandler
        {
            AllowAutoRedirect = false,
            UseCookies = false,
            PooledConnectionLifetime = TimeSpan.FromMinutes(5),
            ConnectTimeout = TimeSpan.FromSeconds(10)
        })
        {
            Timeout = Timeout.InfiniteTimeSpan
        };
    }

    public async Task<Result<SongLyrics?>> FindAsync(LyricsQuery query, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(query);
        if (ct.IsCancellationRequested)
            return Result.Cancelled<SongLyrics?>();
        if (string.IsNullOrWhiteSpace(query.Title) || string.IsNullOrWhiteSpace(query.Artist))
            return Result.Success<SongLyrics?>(null);

        using var timeout = new CancellationTokenSource(_timeout, _time);
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(ct, timeout.Token);
        try
        {
            var address = new Uri($"{_address}?track_name={Escape(query.Title)}&artist_name={Escape(query.Artist)}");
            using var request = new HttpRequestMessage(HttpMethod.Get, address);
            request.Headers.UserAgent.ParseAdd("Lunar");
            request.Headers.Accept.ParseAdd("application/json");

            using var response = await _client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, linked.Token).ConfigureAwait(false);
            if (response.StatusCode == HttpStatusCode.NotFound)
                return Result.Success<SongLyrics?>(null);
            if (!response.IsSuccessStatusCode)
            {
                Log((int)response.StatusCode == 429 ? "lyrics.request.limited" : "lyrics.request.refused", ErrorCode.DeviceUnavailable);
                return Result.Failure<SongLyrics?>(new OperationError(ErrorCode.DeviceUnavailable, "The lyrics service refused the request.", retryable: true));
            }

            var bytes = response.Content.Headers.ContentLength is > MaxReplyBytes ? null : await ReadBoundedAsync(response, linked.Token).ConfigureAwait(false);
            if (bytes is null)
                return NotUnderstood("lyrics.reply.too_large");
            return Result.Success(Choose(bytes, query));
        }
        catch (JsonException)
        {
            return NotUnderstood("lyrics.reply.unusable");
        }
        catch (OperationCanceledException)
        {
            if (ct.IsCancellationRequested)
                return Result.Cancelled<SongLyrics?>();
            Log("lyrics.request.timeout", ErrorCode.Timeout);
            return Result.Failure<SongLyrics?>(new OperationError(ErrorCode.Timeout, "The lyrics service did not answer in time.", retryable: true));
        }
        catch (Exception ex) when (ex is HttpRequestException or IOException)
        {
            Log("lyrics.request.failed", ErrorCode.DeviceUnavailable, ex.GetType());
            return Result.Failure<SongLyrics?>(new OperationError(ErrorCode.DeviceUnavailable, "The lyrics service could not be reached.", retryable: true));
        }
    }

    public void Dispose() => _client.Dispose();

    /// <summary>
    /// The best answer by the same artist: timed lyrics of the same recording, then untimed ones of it, then the words of another version without their
    /// times. Null when there is none.
    /// </summary>
    internal static SongLyrics? Choose(byte[] reply, LyricsQuery query)
    {
        using var document = JsonDocument.Parse(reply);
        if (document.RootElement.ValueKind != JsonValueKind.Array)
            throw new JsonException("The reply is not a list.");

        var artist = Plain(query.Artist);
        var title = Plain(query.Title);
        SongLyrics? plain = null;
        SongLyrics? other = null;
        foreach (var item in document.RootElement.EnumerateArray())
        {
            if (item.ValueKind != JsonValueKind.Object || !Alike(Plain(Text(item, "artistName")), artist) || !Alike(Plain(Text(item, "trackName")), title))
                continue;

            var synced = Text(item, "syncedLyrics");
            var words = Text(item, "plainLyrics");
            if (SameRecording(item, query.Duration))
            {
                if (LrcParser.Parse(synced) is { IsTimed: true } timed)
                    return timed;
                plain ??= LrcParser.Parse(words);
            }
            else if (other is null && LrcParser.Parse(words.Length > 0 ? words : synced) is { } found)
            {
                other = new SongLyrics([.. found.Lines.Select(line => new LyricLine(TimeSpan.Zero, line.Text))], IsTimed: false);
            }
        }

        return plain ?? other;
    }

    private static bool SameRecording(JsonElement item, TimeSpan? duration) =>
        duration is { } wanted && wanted > TimeSpan.Zero
        && item.TryGetProperty("duration", out var value) && value.ValueKind == JsonValueKind.Number && value.TryGetDouble(out var seconds)
        && Math.Abs(seconds - wanted.TotalSeconds) <= SameRecordingSeconds;

    private static string Text(JsonElement item, string name) =>
        item.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() ?? string.Empty : string.Empty;

    private static bool Alike(string found, string wanted) =>
        found.Length > 0 && wanted.Length > 0
        && (found.Contains(wanted, StringComparison.Ordinal) || wanted.Contains(found, StringComparison.Ordinal));

    // Letters and digits only, without accents or case, so "Beyoncé" and "BEYONCE" are the same.
    private static string Plain(string text)
    {
        var plain = new StringBuilder(text.Length);
        foreach (var c in text.Normalize(NormalizationForm.FormD))
        {
            if (char.IsLetterOrDigit(c) && CharUnicodeInfo.GetUnicodeCategory(c) != UnicodeCategory.NonSpacingMark)
                plain.Append(char.ToLowerInvariant(c));
        }

        return plain.ToString();
    }

    private static string Escape(string value)
    {
        var text = value.Trim();
        if (text.Length > MaxValueLength)
            text = text[..(char.IsHighSurrogate(text[MaxValueLength - 1]) ? MaxValueLength - 1 : MaxValueLength)];
        return Uri.EscapeDataString(text);
    }

    private Result<SongLyrics?> NotUnderstood(string eventId)
    {
        Log(eventId, ErrorCode.InvalidInput);
        return Result.Failure<SongLyrics?>(new OperationError(ErrorCode.InvalidInput, "The lyrics service's reply was not understood.", retryable: true));
    }

    private static async Task<byte[]?> ReadBoundedAsync(HttpResponseMessage response, CancellationToken ct)
    {
        await using var stream = await response.Content.ReadAsStreamAsync(ct).ConfigureAwait(false);
        using var buffer = new MemoryStream();
        var chunk = new byte[16384];
        int read;
        while ((read = await stream.ReadAsync(chunk, ct).ConfigureAwait(false)) > 0)
        {
            if (buffer.Length + read > MaxReplyBytes)
                return null;
            buffer.Write(chunk, 0, read);
        }

        return buffer.ToArray();
    }

    private void Log(string eventId, ErrorCode code, Type? exceptionType = null) =>
        _log?.Write(new DiagnosticEvent(DiagnosticLevel.Warning, eventId, Component, "Find", code, ExceptionType: exceptionType));
}
