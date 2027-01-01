using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using Lunar.Application.Abstractions.Shell;
using Lunar.Domain.Shared;

namespace Lunar.Windows.Shell;

/// <summary><see cref="ITaskbarGuard"/>: this same program, started with <see cref="Switch"/> and the process to wait for.</summary>
public sealed class TaskbarGuardProcess(string program) : ITaskbarGuard
{
    public const string Switch = "--taskbar-guard";

    private readonly Lock _gate = new();
    private Process? _process;

    public Result Start()
    {
        lock (_gate)
        {
            if (_process is { HasExited: false })
                return Result.Success();
            _process?.Dispose();
            _process = null;
            try
            {
                _process = Process.Start(new ProcessStartInfo(program, [Switch, System.Environment.ProcessId.ToString(CultureInfo.InvariantCulture)])
                {
                    UseShellExecute = false,
                    CreateNoWindow = true,
                    WorkingDirectory = Path.GetDirectoryName(program) ?? string.Empty
                });
                return _process is null ? Failed() : Result.Success();
            }
            catch (Exception ex) when (ex is Win32Exception or InvalidOperationException or IOException)
            {
                return Failed();
            }
        }
    }

    public void Stop()
    {
        lock (_gate)
        {
            try
            {
                _process?.Kill();
            }
            catch (Exception ex) when (ex is Win32Exception or InvalidOperationException)
            {
                // It has ended by itself.
            }

            _process?.Dispose();
            _process = null;
        }
    }

    /// <summary>Lets go of the handle only: a guard that still runs has something to repair and ends by itself.</summary>
    public void Dispose()
    {
        lock (_gate)
        {
            _process?.Dispose();
            _process = null;
        }
    }

    /// <summary>The process to wait for, or null when these arguments do not start a guard.</summary>
    public static int? From(IReadOnlyList<string> args) =>
        args.Count == 2 && args[0] == Switch && int.TryParse(args[1], NumberStyles.None, CultureInfo.InvariantCulture, out var id) ? id : null;

    /// <summary>Sleeps until the process has ended, however it ended.</summary>
    public static void WaitFor(int processId)
    {
        try
        {
            using var process = Process.GetProcessById(processId);
            process.WaitForExit();
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or Win32Exception)
        {
            // It has already ended.
        }
    }

    private static Result Failed() => Result.Failure(new OperationError(ErrorCode.IoFailure, "The taskbar guard could not be started."));
}
