namespace Lunar.Application.Abstractions.System;

/// <summary>Windows' own notification sound, as the user chose it (ADR-0045). Do Not Disturb silences Windows, so Lunar plays it for what it shows.</summary>
public interface INotificationSound
{
    /// <summary>Plays it once and returns at once. Silent when the user has chosen none. Never throws.</summary>
    void Play();
}
