namespace Lunar.Application.Abstractions.Shell;

/// <summary>
/// Gives the title bar that Windows draws around one of Lunar's ordinary windows the colour of the window (ADR-0048). Decoration only: where Windows
/// does not offer it nothing happens, so there is nothing to report. The handle is the window's HWND as a number. Callable from any thread.
/// </summary>
public interface IWindowFrame
{
    /// <param name="windowHandle">A window of this process.</param>
    /// <param name="dark">Light words and buttons, for a dark colour.</param>
    /// <param name="color">0xRRGGBB, or null for the colour Windows would use itself.</param>
    void Paint(nint windowHandle, bool dark, int? color);
}
