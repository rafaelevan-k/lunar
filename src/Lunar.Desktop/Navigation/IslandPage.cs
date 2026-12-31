namespace Lunar.Desktop.Navigation;

/// <summary>The pages of the open island, in the order they are shown (ADR-0032 §7). Code asks for a page by name, never by its number.</summary>
public enum IslandPage
{
    System,
    Media,
    Pomodoro,
    Converter,
    Notes,
    Usage
}
