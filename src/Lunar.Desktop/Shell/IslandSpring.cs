namespace Lunar.Desktop.Shell;

/// <summary>
/// One length on a damped spring (ADR-0035). It is solved exactly for any step, so a late frame lands where it should, and a new target keeps the
/// speed, so turning around half way has no jump. Pure arithmetic.
/// </summary>
internal sealed class IslandSpring(double value)
{
    public double Value { get; private set; } = value;

    public double Speed { get; private set; }

    public double Target { get; set; } = value;

    /// <summary>Within a fifth of a DIP and hardly moving: nobody can see the rest.</summary>
    public bool IsSettled => Math.Abs(Value - Target) < 0.2 && Math.Abs(Speed) < 10;

    /// <param name="seconds">Time since the last step.</param>
    /// <param name="period">Seconds of one undamped swing: how quick the spring is.</param>
    /// <param name="damping">Below 1 it goes past the target once: about 2 % at 0.78, nothing one can see at 0.95.</param>
    public void Step(double seconds, double period, double damping)
    {
        if (seconds <= 0)
            return;
        var w = 2 * Math.PI / period;
        var wd = w * Math.Sqrt(1 - (damping * damping));
        var x = Value - Target;
        var decay = Math.Exp(-damping * w * seconds);
        var (sin, cos) = Math.SinCos(wd * seconds);
        var b = (Speed + (damping * w * x)) / wd;
        Value = Target + (decay * ((x * cos) + (b * sin)));
        Speed = decay * ((Speed * cos) - (((x * w * w) + (damping * w * Speed)) / wd * sin));
    }

    /// <summary>Jumps to a value and stays there.</summary>
    public void Place(double value)
    {
        Value = Target = value;
        Speed = 0;
    }
}
