using Lunar.Application.Abstractions.System;

namespace Lunar.Application.Notices;

/// <summary>
/// When the battery gives a notice (ADR-0038): the charger is connected, or the charge falls to 20 % and to 10 % without it, once each until the
/// charger is back. The first reading only says where things stand. Not thread-safe.
/// </summary>
public sealed class PowerNotices
{
    private static readonly int[] Marks = [20, 10];

    private PowerReading? _last;
    private int _passed; // how many marks gave their notice, or were passed before Lunar looked

    public Notice? Next(PowerReading now)
    {
        var last = _last;
        _last = now;
        var passed = now.OnCharger ? 0 : Marks.Count(mark => now.Percent <= mark);
        if (last is null)
        {
            _passed = passed;
            return null;
        }

        if (now.OnCharger)
        {
            _passed = 0;
            return last.Value.OnCharger ? null : new Notice(NoticeKind.ChargerConnected, now.Percent);
        }

        if (passed <= _passed)
            return null; // never lower again: a charge that flickers around a mark warns once
        _passed = passed;
        return new Notice(NoticeKind.BatteryLow, now.Percent);
    }

    /// <summary>The low-battery notice could not be shown: the next reading may give it again.</summary>
    public void WarnAgain() => _passed = Math.Max(0, _passed - 1);

    /// <summary>Forgets everything; the next reading is a first one.</summary>
    public void Reset()
    {
        _last = null;
        _passed = 0;
    }
}
