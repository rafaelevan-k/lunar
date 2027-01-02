using Lunar.Domain.Shared;

namespace Lunar.Application.Abstractions.System;

/// <summary>What is being downloaded in one place, added up. Sizes only: no name and no address leaves the adapter.</summary>
/// <param name="Count">How many downloads.</param>
/// <param name="Done">Bytes that are there.</param>
/// <param name="Total">Bytes of all of them, or null when one of them does not tell its size. Never guessed.</param>
/// <param name="BytesPerSecond">Bytes, not bits; null when it is not known yet.</param>
/// <param name="IsPaused">All of them are paused.</param>
/// <param name="IsEstimate"><paramref name="Done"/> is worked out from what was counted since the start, or from a speed that is told once a minute.</param>
public sealed record DownloadProgress(int Count, long Done, long? Total, double? BytesPerSecond, bool IsPaused, bool IsEstimate);

/// <summary>The running downloads; null where there is none.</summary>
public readonly record struct DownloadReading(DownloadProgress? Browsers, DownloadProgress? Steam);

/// <summary>
/// The running downloads of Chrome, Edge and other Chromium browsers, and of Steam (ADR-0049). Looks every second while something runs, every few seconds
/// otherwise, and not at all unless asked to. Finished, failed and cancelled downloads leave the reading. Callable from any thread.
/// </summary>
public interface IDownloadSource : IDisposable
{
    /// <summary>Follows what is asked for and forgets the rest; with both false nothing runs and nothing is kept. Fails with <see cref="ErrorCode.InvalidInput"/> after disposal.</summary>
    Result Follow(bool browsers, bool steam);

    /// <summary>Nobody can see it: nothing runs until the next <see cref="Follow"/>. No event is raised afterwards, except one that is already running.</summary>
    void Pause();

    /// <summary>Something changed; the first one comes soon after each <see cref="Follow"/>. Raised on a thread-pool thread, one at a time; a throwing handler is isolated.</summary>
    event Action<DownloadReading>? Changed;
}
