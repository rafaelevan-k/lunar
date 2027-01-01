using Lunar.Application.Shell.Models;

namespace Lunar.Application.Abstractions.Shell;

/// <summary>What is behind a pane of glass (ADR-0049), already made small and soft.</summary>
/// <param name="Area">The part of the screen it shows, in physical pixels.</param>
/// <param name="Pixels">Blue, green and red of each pixel (0x00RRGGBB), rows from the top. Nobody else writes to it.</param>
public sealed record BackdropPicture(PixelRect Area, int Width, int Height, int[] Pixels);

/// <summary>
/// Looks at a part of the screen for the glass of Lunar's windows. Those windows are left out of screen copies (ADR-0019), so they are not in it.
/// The pictures stay in memory; nothing is written, kept or logged.
/// </summary>
public interface IScreenBackdrop
{
    /// <summary>A new watch, which does nothing before its first <see cref="IBackdropWatch.Look"/>.</summary>
    /// <param name="changed">Called on a thread of the watch whenever what is behind changed; must not throw.</param>
    IBackdropWatch Watch(Action<BackdropPicture> changed);
}

/// <summary>One watch; ends with <see cref="IDisposable.Dispose"/>. Callable from any thread.</summary>
public interface IBackdropWatch : IDisposable
{
    /// <summary>
    /// Watches this part of the screen from now on: often while something in it changes, rarely while nothing does. The next picture always comes.
    /// </summary>
    /// <param name="blur">How soft the picture is, in pixels of the small picture; 0 or more.</param>
    void Look(PixelRect area, int blur);

    /// <summary>Nothing is read until the next <see cref="Look"/>.</summary>
    void Pause();
}
