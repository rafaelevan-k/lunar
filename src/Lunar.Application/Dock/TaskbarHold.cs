using System.Globalization;
using Lunar.Application.Abstractions.Diagnostics;
using Lunar.Application.Abstractions.Shell;
using Lunar.Application.Abstractions.System;
using Lunar.Application.Shell.Models;
using Lunar.Domain.Shared;

namespace Lunar.Application.Dock;

/// <summary>
/// Keeps the Windows taskbar away while the dock is on, and always puts back what was there (ADR-0049).
/// - A marker on disk is written before anything changes. It repairs an unexpected stop at the next start.
/// - A guard process does the same at once when Lunar is ended by force.
/// - When Windows makes a new taskbar, that one steps aside too; what comes back is still the user's first choice.
/// - When the taskbar does not step aside, it is put back and stays.
///
/// Calls are serialized and never throw; what fails is logged with a code.
/// </summary>
public sealed class TaskbarHold : IDisposable
{
    private const string Component = "TaskbarHold";

    private readonly SemaphoreSlim _gate = new(1, 1);
    private readonly ITaskbarControl _taskbar;
    private readonly IFocusSessionMarker _marker;
    private readonly ITaskbarGuard _guard;
    private readonly int _processId;
    private readonly IDiagnosticLog? _log;
    private volatile bool _closed;
    private volatile bool _held;
    private bool _before; // under the gate
    private PixelRect _display = new(0, 0, 0, 0); // under the gate
    private readonly Queue<long> _returns = []; // under the gate
    internal const int MaxReturns = 12;
    private const long ReturnsWithin = 30_000;

    /// <param name="marker">A marker of its own, never the one of the focus timer.</param>
    /// <param name="processId">The process that holds the taskbar; written to the marker so a guard only repairs its own.</param>
    public TaskbarHold(ITaskbarControl taskbar, IFocusSessionMarker marker, ITaskbarGuard guard, int processId, IDiagnosticLog? log = null)
    {
        ArgumentNullException.ThrowIfNull(taskbar);
        ArgumentNullException.ThrowIfNull(marker);
        ArgumentNullException.ThrowIfNull(guard);
        _taskbar = taskbar;
        _marker = marker;
        _guard = guard;
        _processId = processId;
        _log = log;
        _taskbar.Renewed += OnRenewed;
    }

    /// <summary>The taskbar is away now.</summary>
    public bool IsHeld => _held;

    /// <summary><see cref="IsHeld"/> ended although nobody asked for it: Windows wants its taskbar there. Raised on a thread-pool thread.</summary>
    public event Action? Lost;

    /// <summary>
    /// Puts back a taskbar that an unexpected stop left away. Used at start-up, by the guard and by the uninstaller.
    /// </summary>
    /// <param name="onlyFrom">Repair only what this process left; null repairs whatever is there.</param>
    /// <returns>True when something was put back. A failure leaves the marker, so a later call tries again.</returns>
    public static async Task<Result<bool>> RepairAsync(ITaskbarControl taskbar, IFocusSessionMarker marker, int? onlyFrom, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(taskbar);
        ArgumentNullException.ThrowIfNull(marker);
        var read = await marker.ReadAsync(ct).ConfigureAwait(false);
        if (read.IsFailure)
            return Result.Failure<bool>(read.Error!);
        if (read.Value is null)
            return Result.Success(false);

        var (owner, before) = Parse(read.Value);
        if (onlyFrom is { } process && owner != process)
            return Result.Success(false);
        var back = taskbar.PutBack(before);
        if (back.IsFailure)
            return Result.Failure<bool>(back.Error!);
        var cleared = await marker.ClearAsync(ct).ConfigureAwait(false);
        return cleared.IsFailure ? Result.Failure<bool>(cleared.Error!) : Result.Success(true);
    }

    /// <summary>Call once at start-up, before <see cref="HoldAsync"/>.</summary>
    public async Task RecoverAsync() => await RunAsync("Recover", async () =>
    {
        if (_held)
            return; // the marker is this run's own
        var repaired = await RepairAsync(_taskbar, _marker, onlyFrom: null, CancellationToken.None).ConfigureAwait(false);
        if (repaired.IsFailure)
            Log(DiagnosticLevel.Warning, "taskbar.recover.failed", "Recover", repaired.Error!.Code);
        else if (repaired.Value)
            Log(DiagnosticLevel.Information, "taskbar.recovered", "Recover");
    }).ConfigureAwait(false);

    /// <summary>Lets the taskbar step aside for a dock on this display. Harmless when nothing changes. Read <see cref="IsHeld"/> afterwards.</summary>
    /// <param name="display">The bounds of the display, in pixels; when the dock goes to another one, call again.</param>
    public async Task HoldAsync(PixelRect display)
    {
        ArgumentNullException.ThrowIfNull(display);
        await RunAsync("Hold", async () =>
        {
            if (_closed || (_held && _display == display))
                return;
            _display = display;
            if (_held)
                await AgainAsync("Move", await _taskbar.StepAsideAsync(display, CancellationToken.None).ConfigureAwait(false)).ConfigureAwait(false);
            else
                await TakeAsync().ConfigureAwait(false);
        }).ConfigureAwait(false);
    }

    /// <summary>Puts the taskbar back. Harmless when it is not held.</summary>
    public async Task LetGoAsync() => await RunAsync("LetGo", async () =>
    {
        if (_held && !_closed)
            await PutBackAsync().ConfigureAwait(false);
    }).ConfigureAwait(false);

    /// <summary>Lunar is closing: the taskbar is back when this completes, and nothing is held from here on.</summary>
    public async Task ShutdownAsync()
    {
        _closed = true;
        await RunAsync("Shutdown", async () =>
        {
            if (_held)
                await PutBackAsync().ConfigureAwait(false);
        }).ConfigureAwait(false);
    }

    /// <summary>Stops listening. Putting the taskbar back is <see cref="ShutdownAsync"/>'s work.</summary>
    public void Dispose()
    {
        _closed = true;
        _taskbar.Renewed -= OnRenewed;
    }

    private static (int Owner, bool Before) Parse(string text)
    {
        var parts = text.Split(';');
        return parts.Length == 2 && int.TryParse(parts[0], NumberStyles.None, CultureInfo.InvariantCulture, out var owner)
            ? (owner, parts[1] == "1")
            : (0, false); // damaged: the normal taskbar
    }

    private async Task TakeAsync()
    {
        var before = _taskbar.HidesItself();
        if (before.IsFailure)
        {
            Log(DiagnosticLevel.Warning, "taskbar.read.failed", "Hold", before.Error!.Code);
            return;
        }

        // A marker that is still there means the last restore failed: what it remembers is the user's choice, not what the taskbar says now.
        var left = await _marker.ReadAsync(CancellationToken.None).ConfigureAwait(false);
        _before = left is { IsSuccess: true, Value: { } text } ? Parse(text).Before : before.Value;
        var marked = await _marker.SaveAsync(string.Create(CultureInfo.InvariantCulture, $"{_processId};{(_before ? 1 : 0)}"), CancellationToken.None).ConfigureAwait(false);
        if (marked.IsFailure)
        {
            Log(DiagnosticLevel.Warning, "taskbar.marker.failed", "Hold", marked.Error!.Code);
            return; // without the marker nothing could repair it
        }

        _held = true;
        StartGuard();
        var aside = await _taskbar.StepAsideAsync(_display, CancellationToken.None).ConfigureAwait(false);
        if (aside.IsFailure)
        {
            Log(DiagnosticLevel.Warning, "taskbar.hold.failed", "Hold", aside.Error!.Code);
            await PutBackAsync().ConfigureAwait(false);
            return;
        }

        var watching = _taskbar.Watch();
        if (watching.IsFailure)
            Log(DiagnosticLevel.Warning, "taskbar.watch.failed", "Hold", watching.Error!.Code);
        Log(DiagnosticLevel.Information, "taskbar.held", "Hold");
    }

    private async Task PutBackAsync()
    {
        _taskbar.StopWatching();
        var back = _taskbar.PutBack(_before);
        _held = false;
        if (back.IsFailure)
        {
            // The marker stays and the guard keeps waiting, so it is repaired when Lunar ends or starts again.
            Log(DiagnosticLevel.Warning, "taskbar.restore.failed", "LetGo", back.Error!.Code);
            return;
        }

        var cleared = await _marker.ClearAsync(CancellationToken.None).ConfigureAwait(false);
        if (cleared.IsFailure)
            Log(DiagnosticLevel.Warning, "taskbar.marker.failed", "LetGo", cleared.Error!.Code);
        _guard.Stop();
        Log(DiagnosticLevel.Information, "taskbar.released", "LetGo");
    }

    private void StartGuard()
    {
        var guard = _guard.Start();
        if (guard.IsFailure)
            Log(DiagnosticLevel.Warning, "taskbar.guard.failed", "Hold", guard.Error!.Code);
    }

    // Already on a thread-pool thread.
    private void OnRenewed() => _ = RunAsync("Renewed", async () =>
    {
        if (!_held || _closed)
            return;
        StartGuard();
        await AgainAsync("Renewed", IsTooOften()
            ? Result.Failure(new OperationError(ErrorCode.Unsupported, "Windows keeps showing its taskbar."))
            : await _taskbar.StepAsideAsync(_display, CancellationToken.None).ConfigureAwait(false)).ConfigureAwait(false);
    });

    private async Task AgainAsync(string operation, Result aside)
    {
        if (aside.IsSuccess)
            return;
        Log(DiagnosticLevel.Warning, "taskbar.hold.failed", operation, aside.Error!.Code);
        await PutBackAsync().ConfigureAwait(false);
        Lost?.Invoke();
    }

    // Never a fight with Windows without an end: after many returns in a short time the taskbar stays.
    private bool IsTooOften()
    {
        var now = Environment.TickCount64;
        _returns.Enqueue(now);
        while (_returns.Peek() < now - ReturnsWithin)
            _returns.Dequeue();
        return _returns.Count > MaxReturns;
    }

    private async Task RunAsync(string operation, Func<Task> work)
    {
        await _gate.WaitAsync().ConfigureAwait(false);
        try
        {
            await work().ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            Log(DiagnosticLevel.Error, "taskbar.hold.crashed", operation, ErrorCode.Unexpected, ex.GetType());
        }
        finally
        {
            _gate.Release();
        }
    }

    private void Log(DiagnosticLevel level, string eventId, string operation, ErrorCode? error = null, Type? exception = null) =>
        _log?.Write(new DiagnosticEvent(level, eventId, Component, operation, error, ExceptionType: exception));
}
