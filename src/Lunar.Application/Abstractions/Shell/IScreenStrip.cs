using Lunar.Application.Shell.Models;
using Lunar.Domain.Shared;

namespace Lunar.Application.Abstractions.Shell;

/// <summary>
/// A strip at the lower or upper edge of a display that Windows keeps free for a window of Lunar, as it does for the taskbar (ADR-0049, ADR-0050):
/// maximized windows stay clear of it. Windows gives it back by itself when that window is gone. Calls Explorer and may wait for it: not for the UI thread.
/// </summary>
public interface IScreenStrip : IDisposable
{
    /// <summary>Reserves the strip, or changes the one of this window. <see cref="ErrorCode.Unsupported"/> when Windows does not give it.</summary>
    /// <param name="window">The handle of the window the strip belongs to.</param>
    /// <param name="height">In physical pixels.</param>
    Result Reserve(nint window, DisplayInfo display, StripEdge edge, int height);

    /// <summary>Gives the strip back. Harmless when there is none.</summary>
    void Release();
}

/// <summary>The edge of a display that a strip lies at.</summary>
public enum StripEdge
{
    Upper,
    Lower
}
