using System.ComponentModel;
using System.Diagnostics;
using Lunar.Application.Abstractions.Diagnostics;
using Lunar.Application.Abstractions.System;
using Lunar.Domain.Shared;

namespace Lunar.Windows.Notifications;

/// <summary>
/// Opens an installed app through the shell's Applications folder (ADR-0045), the list behind the Start menu. Only an entry of that folder can be opened
/// this way: the id is checked first, so it cannot leave the folder, and it is passed as the one thing to open, never as part of a command line.
/// </summary>
public sealed class WindowsAppLauncher : IAppLauncher
{
    internal const string AppsFolder = @"shell:AppsFolder\";
    private const int MaxLength = 260;

    private readonly Action<string> _start;
    private readonly IDiagnosticLog? _log;

    public WindowsAppLauncher(IDiagnosticLog? log = null)
        : this(StartShell, log)
    {
    }

    internal WindowsAppLauncher(Action<string> start, IDiagnosticLog? log = null)
    {
        _start = start;
        _log = log;
    }

    public Result Open(string appId)
    {
        if (!IsAppId(appId))
            return Result.Failure(new OperationError(ErrorCode.InvalidInput, "That app cannot be opened from here."));

        try
        {
            _start(AppsFolder + appId);
            return Result.Success();
        }
        catch (Exception ex) when (ex is Win32Exception or InvalidOperationException or IOException or PlatformNotSupportedException
            or UnauthorizedAccessException or NotSupportedException or ObjectDisposedException or ArgumentException)
        {
            _log?.Write(new DiagnosticEvent(DiagnosticLevel.Warning, "app.open.failed", "Notifications", "Open", ErrorCode.IoFailure, ExceptionType: ex.GetType()));
            return Result.Failure(new OperationError(ErrorCode.IoFailure, "The app could not be opened.", retryable: true));
        }
    }

    /// <summary>
    /// A package's id ("Name_hash!App"), a registered one ("Company.App") or one Windows made from a path below a known folder ("{guid}\Folder\app.exe").
    /// A drive, a share, a web address, a switch, a quote or a step upward ("..") has characters or parts that are refused here.
    /// </summary>
    internal static bool IsAppId(string? appId)
    {
        if (string.IsNullOrEmpty(appId) || appId.Length > MaxLength || !(char.IsLetterOrDigit(appId[0]) || appId[0] == '{'))
            return false;
        return appId.All(c => char.IsLetterOrDigit(c) || c is '.' or '_' or '-' or '!' or '{' or '}' or '\\' or ' ' or '(' or ')' or '+' or '&')
            && appId.Split('\\').All(part => part.Trim('.', ' ').Length > 0 && part == part.Trim());
    }

    private static void StartShell(string item)
    {
        using var process = Process.Start(new ProcessStartInfo(item) { UseShellExecute = true });
    }
}
