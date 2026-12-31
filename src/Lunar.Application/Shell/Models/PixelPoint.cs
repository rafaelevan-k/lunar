namespace Lunar.Application.Shell.Models;

/// <summary>A point in physical screen pixels; may be negative on monitors left of or above the primary.</summary>
public readonly record struct PixelPoint(int X, int Y);
