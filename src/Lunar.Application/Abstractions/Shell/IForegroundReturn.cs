namespace Lunar.Application.Abstractions.Shell;

/// <summary>
/// Gives the keyboard back to the app the user came from (ADR-0032 §2). Nothing about that app is read, kept or logged but its window. Not
/// thread-safe: use it from one thread.
/// </summary>
public interface IForegroundReturn
{
    /// <summary>Remembers the window that has the keyboard now. Call before Lunar takes it.</summary>
    void Remember();

    /// <summary>Forgets the remembered window.</summary>
    void Forget();

    /// <summary>
    /// Gives the keyboard to the remembered window and forgets it. False when nothing was remembered, or when that window is gone, hidden,
    /// minimized or not accepted by Windows. Call only while Lunar has the keyboard, so nobody else loses it.
    /// </summary>
    bool Return();
}
