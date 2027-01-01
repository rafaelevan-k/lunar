using Lunar.Application.Dock;
using Lunar.Infrastructure.Focus;
using Lunar.Windows.Shell;

namespace Lunar.Desktop;

/// <summary>
/// The entry point. Started as the taskbar guard (ADR-0049), this process only sleeps until Lunar has ended and then puts the Windows taskbar back if
/// Lunar could not; it never loads the interface, so it stays small. Everything else is <see cref="App"/>.
/// </summary>
internal static class Program
{
    private static readonly TimeSpan RepairTimeout = TimeSpan.FromSeconds(30);

    [STAThread]
    internal static int Main(string[] args)
    {
        if (TaskbarGuardProcess.From(args) is { } guarded)
            return Guard(guarded);

        App.Main();
        return Environment.ExitCode;
    }

    private static int Guard(int processId)
    {
        TaskbarGuardProcess.WaitFor(processId);
        using var taskbar = new WindowsTaskbarControl();
        var marker = new FileFocusSessionMarker(fileName: FileFocusSessionMarker.TaskbarFileName);
        var end = DateTime.UtcNow + RepairTimeout;
        while (true)
        {
            // Nothing to repair when Lunar ended the usual way: its marker is gone. Without a taskbar (Explorer is starting) it tries again.
            if (TaskbarHold.RepairAsync(taskbar, marker, processId, CancellationToken.None).GetAwaiter().GetResult().IsSuccess)
                return 0;
            if (DateTime.UtcNow > end)
                return 1; // the marker stays, so the next start of Lunar repairs it
            Thread.Sleep(500);
        }
    }
}
