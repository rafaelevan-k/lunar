using System;

namespace Lunar.Desktop.Spike.Motion;

/// <summary>
/// One value on a damped spring (ADR-0034 §3), solved exactly, so a late frame lands where it should. A new target keeps the speed, so turning
/// around in the middle of a movement has no jump.
/// </summary>
internal sealed class Spring(double value)
{
    /// <summary>About 2 % past the target: exp(-pi * z / sqrt(1 - z^2)) with z = 0.78.</summary>
    internal const double Damping = 0.78;

    public double Value { get; private set; } = value;

    public double Speed { get; private set; }

    public double Target { get; set; } = value;

    public bool IsSettled => Math.Abs(Value - Target) < 0.2 && Math.Abs(Speed) < 10;

    /// <param name="period">Seconds of one undamped swing: how quick the spring is.</param>
    public void Step(double seconds, double period)
    {
        var w = 2 * Math.PI / period;
        var wd = w * Math.Sqrt(1 - (Damping * Damping));
        var x = Value - Target;
        var decay = Math.Exp(-Damping * w * seconds);
        var (sin, cos) = Math.SinCos(wd * seconds);
        var b = (Speed + (Damping * w * x)) / wd;
        Value = Target + (decay * ((x * cos) + (b * sin)));
        Speed = decay * ((Speed * cos) - (((x * w * w) + (Damping * w * Speed)) / wd * sin));
    }

    public void Rest()
    {
        Value = Target;
        Speed = 0;
    }
}
