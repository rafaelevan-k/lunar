using Lunar.Domain.Shared;

namespace Lunar.Application.Abstractions.System;

/// <summary>How much of this PC is in use, each in percent from 0 to 100; null when Windows does not tell it, which is never the same as 0.</summary>
/// <param name="Memory">Of the memory.</param>
/// <param name="Processor">Of all processors together, since the reading before.</param>
/// <param name="Graphics">Of the busiest part of the busiest graphics card, as Task Manager shows it.</param>
public readonly record struct PcLoad(double? Memory, double? Processor, double? Graphics);

/// <summary>
/// The use of this PC (ADR-0049), read every two seconds between <see cref="Start"/> and <see cref="Stop"/> and never otherwise. Only the three totals leave
/// the adapter: which programs use how much is neither kept nor logged. Callable from any thread.
/// </summary>
public interface IPcLoadSource : IDisposable
{
    /// <summary>Begins reading in the background. Harmless when already started. Fails with <see cref="ErrorCode.InvalidInput"/> after disposal.</summary>
    Result Start();

    /// <summary>Ends reading; no event is raised afterwards, except one that is already running. It can be started again.</summary>
    void Stop();

    /// <summary>A new reading, the first about half a second after each start. Raised on a thread-pool thread, one at a time; a throwing handler is isolated.</summary>
    event Action<PcLoad>? Changed;
}
