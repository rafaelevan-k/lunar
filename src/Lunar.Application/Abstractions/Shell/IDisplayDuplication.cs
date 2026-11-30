using Lunar.Domain.Shared;

namespace Lunar.Application.Abstractions.Shell;

/// <summary>
/// Whether Windows is duplicating the screen right now (Win+P → Duplicate, ADR-0029): one desktop image is sent to
/// two or more physical outputs, such as the laptop panel and an HDMI projector. Extend, "PC screen only" and "Second
/// screen only" are not duplication. There is no change event of its own: callers re-ask on
/// <see cref="IWindowEnvironment.DisplaysChanged"/>. No native type crosses this port; expected failures are
/// <see cref="Result"/> failures, never exceptions. Callable from any thread.
/// </summary>
public interface IDisplayDuplication
{
    /// <summary>
    /// Synchronous and fast. True when any desktop image is shown on more than one active output. Fails with
    /// <see cref="ErrorCode.DeviceUnavailable"/> when Windows cannot report the layout (for example a locked or
    /// remote session) and <see cref="ErrorCode.AccessDenied"/> when it refuses; callers then must not assume
    /// duplication.
    /// </summary>
    Result<bool> IsDuplicating();
}
