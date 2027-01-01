using Lunar.Application.Notifications;
using Lunar.Domain.Shared;

namespace Lunar.Application.Abstractions.System;

/// <summary>
/// The notifications other apps send to Windows while Lunar runs (ADR-0045). They are only read: none is removed, changed, stored or logged. Nothing is
/// looked at before <see cref="Start"/> or after <see cref="Stop"/>.
/// </summary>
public interface INotificationFeed : IDisposable
{
    /// <summary>
    /// A notification that came after the start, the oldest first. Those that were there already are never reported. Raised on an arbitrary thread, one at
    /// a time; a throwing handler is isolated.
    /// </summary>
    event Action<AppNotification>? Arrived;

    /// <summary>
    /// Begins; harmless when already started. Returns at once: Windows' permission and the first look follow in the background, and a permission that is
    /// missing is asked about again at a slow pace. Fails with <see cref="ErrorCode.InvalidInput"/> after disposal.
    /// </summary>
    Result Start();

    /// <summary>Ends; nothing is raised afterwards, except one that is already running. It can be started again.</summary>
    void Stop();
}
