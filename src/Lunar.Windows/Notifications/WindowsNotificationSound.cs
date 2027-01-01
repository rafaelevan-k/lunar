using System.Runtime.InteropServices;
using Lunar.Application.Abstractions.Diagnostics;
using Lunar.Application.Abstractions.System;
using Lunar.Domain.Shared;

namespace Lunar.Windows.Notifications;

/// <summary>
/// The "Notification" sound of the user's own sound scheme (ADR-0045), played by Windows with the volume of its system sounds. When the scheme has none,
/// nothing is heard, not even the default beep.
/// </summary>
public sealed class WindowsNotificationSound : INotificationSound
{
    private const string Alias = "Notification.Default";
    private const uint Asynchronous = 0x0001;
    private const uint NoDefault = 0x0002;
    private const uint IsAlias = 0x00010000;
    private const uint SystemSound = 0x00200000;

    private readonly Func<string, uint, bool> _play;
    private readonly IDiagnosticLog? _log;

    public WindowsNotificationSound(IDiagnosticLog? log = null)
        : this((alias, flags) => PlaySound(alias, 0, flags), log)
    {
    }

    internal WindowsNotificationSound(Func<string, uint, bool> play, IDiagnosticLog? log = null)
    {
        _play = play;
        _log = log;
    }

    public void Play()
    {
        try
        {
            _play(Alias, Asynchronous | NoDefault | IsAlias | SystemSound); // false only means that there was nothing to play
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            _log?.Write(new DiagnosticEvent(DiagnosticLevel.Warning, "notifications.sound.failed", "Notifications", "Play", ErrorCode.Unsupported, ExceptionType: ex.GetType()));
        }
    }

    // DllImport rather than LibraryImport: the generator would require AllowUnsafeBlocks for the whole project.
    [DllImport("winmm.dll", EntryPoint = "PlaySoundW", CharSet = CharSet.Unicode, ExactSpelling = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool PlaySound(string sound, nint module, uint flags);
}
