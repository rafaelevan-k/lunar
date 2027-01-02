namespace Lunar.Application.System.Models;

/// <summary>A Wi-Fi network in reach (ADR-0050).</summary>
/// <param name="Name">Never store or log it.</param>
/// <param name="Signal">0 to 100.</param>
/// <param name="IsKnown">Windows has what it takes to join it.</param>
public sealed record WifiNetwork(string Name, int Signal, bool IsSecured, bool IsConnected, bool IsKnown)
{
    /// <summary>Without the name, so that it cannot get into a log by accident.</summary>
    public override string ToString() => "Wi-Fi network";
}
