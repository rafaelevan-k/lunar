using System.Runtime.InteropServices;
using Lunar.Application.Abstractions.Diagnostics;
using Lunar.Application.Abstractions.Shell;
using Lunar.Domain.Shared;

namespace Lunar.Windows.Display;

/// <summary>
/// <see cref="IDisplayDuplication"/> with <c>QueryDisplayConfig(QDC_ONLY_ACTIVE_PATHS)</c> (ADR-0029). Each active path
/// joins one source (a desktop image) to one target (a physical output); a source with two or more targets is
/// duplicated. The layout can change between asking for the buffer sizes and reading it, so that case is retried a
/// bounded number of times. A failure is logged with a fixed event name and its error code only: no display name,
/// device path or adapter id is ever logged.
/// </summary>
public sealed class WindowsDisplayDuplication : IDisplayDuplication
{
    internal const int MaxAttempts = 3;

    internal const int ErrorSuccess = 0;
    internal const int ErrorAccessDenied = 5;
    internal const int ErrorInsufficientBuffer = 122;

    private readonly IDisplayConfigNative _native;
    private readonly IDiagnosticLog? _log;

    public WindowsDisplayDuplication(IDiagnosticLog? log = null)
        : this(new User32DisplayConfig(), log)
    {
    }

    internal WindowsDisplayDuplication(IDisplayConfigNative native, IDiagnosticLog? log = null)
    {
        _native = native;
        _log = log;
    }

    public Result<bool> IsDuplicating()
    {
        var error = ErrorInsufficientBuffer;
        for (var attempt = 0; attempt < MaxAttempts && error == ErrorInsufficientBuffer; attempt++)
        {
            error = _native.QueryActivePaths(out var paths);
            if (error == ErrorSuccess)
                return Result.Success(DisplayDuplicationRule.IsDuplicating(paths));
        }

        var code = error == ErrorAccessDenied ? ErrorCode.AccessDenied : ErrorCode.DeviceUnavailable;
        _log?.Write(new DiagnosticEvent(DiagnosticLevel.Warning, "display.duplicate.failed", "Display", "IsDuplicating", code));
        return Result.Failure<bool>(new OperationError(code, code == ErrorCode.AccessDenied
            ? "Windows refused to report how the screens are set up."
            : "Windows could not report how the screens are set up."));
    }
}

/// <summary>One active display path: a source (desktop image) shown on a target (physical output).</summary>
internal readonly record struct DisplayPath(long SourceAdapter, uint SourceId, long TargetAdapter, uint TargetId);

/// <summary>The pure rule behind <see cref="WindowsDisplayDuplication"/>, testable without real displays.</summary>
internal static class DisplayDuplicationRule
{
    /// <summary>True when any source is shown on two or more distinct targets.</summary>
    internal static bool IsDuplicating(IReadOnlyList<DisplayPath> paths) =>
        paths
            .GroupBy(p => (p.SourceAdapter, p.SourceId))
            .Any(source => source.Select(p => (p.TargetAdapter, p.TargetId)).Distinct().Skip(1).Any());
}

/// <summary>The user32 calls behind <see cref="WindowsDisplayDuplication"/>, so the result mapping can be tested.</summary>
internal interface IDisplayConfigNative
{
    /// <summary>
    /// Sizes the buffers and reads the active paths once. Returns the Win32 error code: 0 on success, 122
    /// (ERROR_INSUFFICIENT_BUFFER) when the layout changed in between.
    /// </summary>
    int QueryActivePaths(out IReadOnlyList<DisplayPath> paths);
}

internal sealed class User32DisplayConfig : IDisplayConfigNative
{
    private const uint QdcOnlyActivePaths = 0x00000002;
    private const uint PathActive = 0x00000001;

    public int QueryActivePaths(out IReadOnlyList<DisplayPath> paths)
    {
        paths = [];
        var error = GetDisplayConfigBufferSizes(QdcOnlyActivePaths, out var pathCount, out var modeCount);
        if (error != 0)
            return error;

        var pathArray = new PathInfo[pathCount];
        var modeArray = new ModeInfo[modeCount];
        error = QueryDisplayConfig(QdcOnlyActivePaths, ref pathCount, pathArray, ref modeCount, modeArray, 0);
        if (error != 0)
            return error;

        var result = new List<DisplayPath>((int)pathCount);
        for (var i = 0; i < pathCount; i++)
        {
            var path = pathArray[i];
            if ((path.Flags & PathActive) == 0)
                continue;
            result.Add(new DisplayPath(path.SourceAdapter.ToInt64(), path.SourceId, path.TargetAdapter.ToInt64(), path.TargetId));
        }

        paths = result;
        return 0;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Luid
    {
        public uint LowPart;
        public int HighPart;

        public readonly long ToInt64() => ((long)HighPart << 32) | LowPart;
    }

    /// <summary>DISPLAYCONFIG_PATH_INFO (72 bytes): source info, target info, flags.</summary>
    [StructLayout(LayoutKind.Sequential)]
    private struct PathInfo
    {
        public Luid SourceAdapter;
        public uint SourceId;
        public uint SourceModeIndex;
        public uint SourceStatus;

        public Luid TargetAdapter;
        public uint TargetId;
        public uint TargetModeIndex;
        public uint OutputTechnology;
        public uint Rotation;
        public uint Scaling;
        public uint RefreshNumerator;
        public uint RefreshDenominator;
        public uint ScanLineOrdering;
        public int TargetAvailable;
        public uint TargetStatus;

        public uint Flags;
    }

    /// <summary>DISPLAYCONFIG_MODE_INFO (64 bytes); its content is not used.</summary>
    [StructLayout(LayoutKind.Sequential, Size = 64)]
    private struct ModeInfo
    {
        public uint InfoType;
    }

    [DllImport("user32.dll")]
    private static extern int GetDisplayConfigBufferSizes(uint flags, out uint pathCount, out uint modeCount);

    [DllImport("user32.dll")]
    private static extern int QueryDisplayConfig(uint flags, ref uint pathCount, [Out] PathInfo[] paths,
        ref uint modeCount, [Out] ModeInfo[] modes, nint currentTopologyId);
}
