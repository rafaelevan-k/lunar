using Lunar.Application.Abstractions.Shell;
using Lunar.Application.Shell.Models;
using Lunar.Domain.Shared;

namespace Lunar.Windows.Shell;

/// <summary><see cref="IScreenStrip"/> with the application bars of Windows (<c>SHAppBarMessage</c>, ADR-0049).</summary>
public sealed class WindowsScreenStrip : IScreenStrip
{
    private const uint New = 0;
    private const uint Remove = 1;
    private const uint QueryPosition = 2;
    private const uint SetPosition = 3;
    private const uint UpperEdge = 1;
    private const uint LowerEdge = 3;
    private const uint Callback = 0x8000 + 0x4C; // WM_APP + something; the window lets it pass

    private readonly Lock _gate = new();
    private nint _window;
    private bool _disposed;

    public Result Reserve(nint window, DisplayInfo display, StripEdge edge, int height)
    {
        ArgumentNullException.ThrowIfNull(display);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(height);
        lock (_gate)
        {
            if (_disposed || window == 0)
                return Result.Failure(new OperationError(ErrorCode.InvalidInput, "There is no window to reserve a strip for."));
            if (_window != window)
            {
                ReleaseCore();
                var bar = TaskbarNative.NewData();
                bar.Window = window;
                bar.Callback = Callback;
                if (TaskbarNative.SHAppBarMessage(New, ref bar) == 0)
                    return Refused();
                _window = window;
            }

            var data = TaskbarNative.NewData();
            data.Window = window;
            var upper = edge == StripEdge.Upper;
            data.Edge = upper ? UpperEdge : LowerEdge;
            data.Area = new TaskbarNative.Rect
            {
                Left = display.Bounds.X,
                Right = display.Bounds.Right,
                Top = upper ? display.Bounds.Y : display.Bounds.Bottom - height,
                Bottom = upper ? display.Bounds.Y + height : display.Bounds.Bottom
            };
            TaskbarNative.SHAppBarMessage(QueryPosition, ref data);
            // Windows moved the edge when something else is there already
            if (upper)
                data.Area.Bottom = data.Area.Top + height;
            else
                data.Area.Top = data.Area.Bottom - height;
            if (TaskbarNative.SHAppBarMessage(SetPosition, ref data) != 0)
                return Result.Success();
            ReleaseCore();
            return Refused();
        }
    }

    public void Release()
    {
        lock (_gate)
            ReleaseCore();
    }

    public void Dispose()
    {
        lock (_gate)
        {
            _disposed = true;
            ReleaseCore();
        }
    }

    private void ReleaseCore()
    {
        if (_window == 0)
            return;
        var data = TaskbarNative.NewData();
        data.Window = _window;
        TaskbarNative.SHAppBarMessage(Remove, ref data);
        _window = 0;
    }

    private static Result Refused() => Result.Failure(new OperationError(ErrorCode.Unsupported, "Windows did not keep the strip free."));
}
