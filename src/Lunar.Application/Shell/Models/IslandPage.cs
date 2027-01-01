namespace Lunar.Application.Shell.Models;

/// <summary>The pages of the open island, in their default order (ADR-0032 §7, ADR-0041). Code asks for a page by name, never by its number.</summary>
public enum IslandPage
{
    System,
    Media,
    Pomodoro,
    Converter,
    Notes,
    Usage
}
