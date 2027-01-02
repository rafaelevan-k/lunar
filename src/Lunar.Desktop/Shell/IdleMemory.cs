using System.Windows.Threading;

namespace Lunar.Desktop.Shell;

/// <summary>
/// Gives back to Windows what a large part of Lunar leaves behind once it is closed: the island, the dock, the tray or the Settings window (FE-79). Lunar is
/// at rest most of the time, and at rest nothing would ever collect it.
/// </summary>
internal static class IdleMemory
{
    /// <summary>Call on the UI thread. It happens when the thread has nothing else to do.</summary>
    /// <param name="then">What is done after that, once the memory is free.</param>
    internal static void GiveBack(Action? then = null) =>
        Dispatcher.CurrentDispatcher.BeginInvoke(DispatcherPriority.ContextIdle, () =>
        {
            GC.Collect(GC.MaxGeneration, GCCollectionMode.Aggressive, blocking: true, compacting: true);
            GC.WaitForPendingFinalizers(); // windows and pictures have memory outside .NET
            GC.Collect(GC.MaxGeneration, GCCollectionMode.Aggressive, blocking: true, compacting: true);
            then?.Invoke();
        });
}
