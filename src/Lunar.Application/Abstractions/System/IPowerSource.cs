using Lunar.Domain.Shared;

namespace Lunar.Application.Abstractions.System;

/// <summary>The battery as the notices need it (ADR-0038).</summary>
/// <param name="OnCharger">The PC is connected to external power.</param>
/// <param name="Percent">The charge, 0 to 100.</param>
public readonly record struct PowerReading(bool OnCharger, int Percent);

/// <summary>
/// The charger and the battery's charge, from Windows' own events: nothing is polled and nothing runs before <see cref="Start"/> or after
/// <see cref="Stop"/>. Lunar changes no power setting. Expected failures are <see cref="Result"/> failures.
/// </summary>
public interface IPowerSource : IDisposable
{
    /// <summary>
    /// Begins listening; harmless when already started. Fails with <see cref="ErrorCode.IoFailure"/> when Windows does not allow it and with
    /// <see cref="ErrorCode.InvalidInput"/> after disposal. A PC without a battery is a success that never raises <see cref="Changed"/>.
    /// </summary>
    Result Start();

    /// <summary>Ends listening; no event is raised afterwards, except one that is already running. It can be started again.</summary>
    void Stop();

    /// <summary>The first reading soon after each start, then one per change. Raised on an arbitrary thread, one at a time; a throwing handler is isolated.</summary>
    event Action<PowerReading>? Changed;
}
