namespace Lunar.Application.Abstractions.System;

/// <summary>Gives memory that Lunar holds but does not use back to Windows (ADR-0049, FE-79).</summary>
public interface IMemoryRelease
{
    /// <summary>
    /// Windows takes every page of Lunar out of the memory in use; what Lunar still needs comes back by itself when it is touched. Only after a large part of
    /// Lunar was switched off for good: done while something moves it would be seen. Callable from any thread; never fails.
    /// </summary>
    void Release();
}
