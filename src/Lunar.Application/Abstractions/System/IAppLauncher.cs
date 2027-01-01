using Lunar.Domain.Shared;

namespace Lunar.Application.Abstractions.System;

/// <summary>Opens the app that a notification came from (ADR-0045).</summary>
public interface IAppLauncher
{
    /// <summary>
    /// Opens the installed app with this user-model id, without any argument. An id that does not look like one fails with
    /// <see cref="ErrorCode.InvalidInput"/> and starts nothing; an app that Windows cannot open fails with <see cref="ErrorCode.IoFailure"/>.
    /// </summary>
    Result Open(string appId);
}
