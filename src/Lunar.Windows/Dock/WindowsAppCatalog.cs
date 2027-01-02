using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using Lunar.Application.Abstractions.Diagnostics;
using Lunar.Application.Abstractions.Shell;
using Lunar.Application.Abstractions.System;
using Lunar.Application.Dock;
using Lunar.Domain.Shared;

namespace Lunar.Windows.Dock;

/// <summary><see cref="IAppCatalog"/> over the shell's Applications folder (ADR-0049). Names and pictures are kept in memory; what fails is logged without the app.</summary>
public sealed class WindowsAppCatalog : IAppCatalog
{
    /// <summary>Sharp for an icon of 48 units that has grown by half at 150 %.</summary>
    internal const int IconPixels = 128;

    private readonly IAppLauncher _launcher;
    private readonly IDiagnosticLog? _log;
    private readonly Dictionary<string, AppFace> _known = new(StringComparer.OrdinalIgnoreCase); // under its own lock
    private readonly SemaphoreSlim _oneAtATime = new(1, 1); // the first pictures come from disk; together they would only wait for each other

    public WindowsAppCatalog(IAppLauncher launcher, IDiagnosticLog? log = null)
    {
        ArgumentNullException.ThrowIfNull(launcher);
        _launcher = launcher;
        _log = log;
    }

    public async Task<AppFace?> DescribeAsync(string app, CancellationToken ct)
    {
        ArgumentException.ThrowIfNullOrEmpty(app);
        lock (_known)
        {
            if (_known.TryGetValue(app, out var known))
                return known;
        }

        await _oneAtATime.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            lock (_known)
            {
                if (_known.TryGetValue(app, out var known))
                    return known;
            }

            var face = await Task.Run(() => AppsFolder.Describe(app, IconPixels), ct).ConfigureAwait(false);
            if (face is not null)
            {
                lock (_known)
                    _known[app] = face;
            }

            return face;
        }
        catch (Exception ex) when (ex is COMException or InvalidCastException or IOException or UnauthorizedAccessException or ArgumentException)
        {
            Warn("dock.app.face.failed", "Describe", ex);
            return null;
        }
        finally
        {
            _oneAtATime.Release();
        }
    }

    public Result Open(string app)
    {
        if (!Path.IsPathFullyQualified(app))
            return _launcher.Open(app);
        if (!IsProgram(app))
            return Result.Failure(new OperationError(ErrorCode.InvalidInput, "That app cannot be opened from here."));
        try
        {
            using var process = Process.Start(new ProcessStartInfo(app) { UseShellExecute = true, WorkingDirectory = Path.GetDirectoryName(app) });
            return Result.Success();
        }
        catch (Exception ex) when (ex is Win32Exception or InvalidOperationException or IOException)
        {
            Warn("dock.app.open.failed", "Open", ex);
            return Result.Failure(new OperationError(ErrorCode.IoFailure, "The app could not be opened.", retryable: true));
        }
    }

    public IReadOnlyList<string> OnTaskbar()
    {
        try
        {
            return [.. TaskbarButtons.Read().Where(AppsFolder.Has)];
        }
        catch (Exception ex) when (ex is COMException or InvalidCastException)
        {
            Warn("dock.taskbar.read.failed", "OnTaskbar", ex);
            return [];
        }
    }

    /// <summary>A program on a drive of this PC. A share, a script or a document is refused.</summary>
    internal static bool IsProgram(string path) =>
        path.Length > 3 && char.IsAsciiLetter(path[0]) && path[1] == ':' && path[2] == '\\'
        && path.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)
        && File.Exists(path);

    private void Warn(string eventId, string operation, Exception ex) =>
        _log?.Write(new DiagnosticEvent(DiagnosticLevel.Warning, eventId, "Dock", operation, ErrorCode.IoFailure, ExceptionType: ex.GetType()));
}
