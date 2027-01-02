using System.Diagnostics;
using System.Runtime.InteropServices;
using Lunar.Application.Abstractions.Diagnostics;
using Lunar.Application.Abstractions.Shell;
using Lunar.Application.Shell.Models;
using Lunar.Domain.Shared;
using Lunar.Windows.Shell;

namespace Lunar.Windows.Dock;

/// <summary>
/// <see cref="IShellPanels"/> with the keys of Windows itself, which also work while the taskbar is away (BE-71). Keys are only sent, never read.
/// </summary>
public sealed class WindowsShellPanels : IShellPanels
{
    private const ushort Win = 0x5B;
    private const ushort LetterB = 0x42;
    private const ushort Enter = 0x0D;
    private const ushort Escape = 0x1B;
    private const string TrayPanel = "TopLevelWindowForOverflowXamlIsland";
    private static readonly TimeSpan Step = TimeSpan.FromMilliseconds(15); // it is moved as soon as it is there
    private static readonly TimeSpan Patience = TimeSpan.FromMilliseconds(900);

    // Windows closes its panel already when the mouse goes down outside it, so by the time the button answers, its own click has done that.
    private static readonly TimeSpan SameClick = TimeSpan.FromMilliseconds(600);
    private static readonly TimeSpan WatchStep = TimeSpan.FromMilliseconds(40);
    private static readonly TimeSpan LongestWatch = TimeSpan.FromMinutes(10);
    private const int Gap = 8;

    private readonly IShellKeys _keys;
    private readonly IDiagnosticLog? _log;
    private Task _watch = Task.CompletedTask;
    private long _closedAt;

    public WindowsShellPanels(IDiagnosticLog? log = null)
        : this(new User32ShellKeys(), log)
    {
    }

    internal WindowsShellPanels(IShellKeys keys, IDiagnosticLog? log = null)
    {
        _keys = keys;
        _log = log;
    }

    public Result OpenStart() => _keys.Press([Win]) ? Result.Success() : Failed("OpenStart", "Windows did not open Start.");

    public async Task<Result> ToggleTrayIconsAsync(TrayIconsPlace? place, CancellationToken ct)
    {
        try
        {
            if (_keys.IsShown(TrayPanel))
            {
                // It closes by itself when another app gets the keyboard, so Escape goes to the panel or the taskbar and never into an app.
                if ((_keys.IsInFront(TrayPanel) || _keys.IsTaskbarInFront())
                    && _keys.Press([Escape])
                    && await UntilAsync(() => !_keys.IsShown(TrayPanel), ct).ConfigureAwait(false))
                {
                    await _watch.ConfigureAwait(false); // it ends with the panel
                    Interlocked.Exchange(ref _closedAt, 0);
                    return Result.Success();
                }

                return Failed("CloseTrayIcons", "Windows did not close the tray icons.");
            }

            if (!_watch.IsCompleted) // closed a moment ago, and not seen yet
                await _watch.ConfigureAwait(false);
            if (Interlocked.Exchange(ref _closedAt, 0) is not 0 and var closed && Stopwatch.GetElapsedTime(closed) < SameClick)
                return Result.Success();

            // Win+B puts the keyboard on the arrow beside the tray icons. Enter is pressed only once it is really there, never into another app.
            if (_keys.Press([Win, LetterB])
                && await UntilAsync(_keys.IsTaskbarInFront, ct).ConfigureAwait(false)
                && _keys.Press([Enter])
                && await UntilAsync(() => _keys.IsShown(TrayPanel), ct).ConfigureAwait(false))
            {
                if (place is { } wanted)
                    Move(wanted);
                _watch = WatchAsync();
                return Result.Success();
            }

            return Failed("OpenTrayIcons", "Windows did not open the tray icons.");
        }
        catch (OperationCanceledException)
        {
            return Result.Cancelled();
        }
    }

    // Only its place changes, for this time: Windows puts it back to its own place whenever it opens. When Windows refuses, it stays there.
    private void Move(TrayIconsPlace place)
    {
        if (_keys.AreaOf(TrayPanel) is not { } panel)
            return;
        var x = Math.Min(place.Arrow.X + ((place.Arrow.Width - panel.Width) / 2), place.Tray.X + place.Tray.Width - panel.Width);
        _keys.MoveTo(TrayPanel, x, place.Below ? place.Tray.Y + place.Tray.Height + Gap : place.Tray.Y - Gap - panel.Height);
    }

    // Only while the panel is open: notes when it closed. Never throws.
    private async Task WatchAsync()
    {
        var opened = Stopwatch.GetTimestamp();
        while (_keys.IsShown(TrayPanel))
        {
            if (Stopwatch.GetElapsedTime(opened) > LongestWatch)
                return;
            await Task.Delay(WatchStep).ConfigureAwait(false);
        }

        Interlocked.Exchange(ref _closedAt, Stopwatch.GetTimestamp());
    }

    private static async Task<bool> UntilAsync(Func<bool> done, CancellationToken ct)
    {
        for (var waited = TimeSpan.Zero; waited < Patience; waited += Step)
        {
            if (done())
                return true;
            await Task.Delay(Step, ct).ConfigureAwait(false);
        }

        return done();
    }

    private Result Failed(string operation, string message)
    {
        _log?.Write(new DiagnosticEvent(DiagnosticLevel.Warning, "dock.panel.failed", "Dock", operation, ErrorCode.Unsupported));
        return Result.Failure(new OperationError(ErrorCode.Unsupported, message));
    }
}

/// <summary>The Windows calls behind <see cref="WindowsShellPanels"/>.</summary>
internal interface IShellKeys
{
    /// <summary>Presses the keys together and lets them go again; false when Windows refuses.</summary>
    bool Press(IReadOnlyList<ushort> keys);

    bool IsTaskbarInFront();

    bool IsInFront(string windowClass);

    bool IsShown(string windowClass);

    /// <summary>In pixels; null when there is no such window.</summary>
    PixelRect? AreaOf(string windowClass);

    void MoveTo(string windowClass, int x, int y);
}

internal sealed class User32ShellKeys : IShellKeys
{
    private const uint Keyboard = 1;
    private const uint KeyUp = 2;
    private const uint NoSize = 0x1;
    private const uint NoOrder = 0x4;
    private const uint NoActivate = 0x10;

    public bool Press(IReadOnlyList<ushort> keys)
    {
        var inputs = keys.Select(key => new Input { Type = Keyboard, Key = key })
            .Concat(keys.Reverse().Select(key => new Input { Type = Keyboard, Key = key, Flags = KeyUp }))
            .ToArray();
        return SendInput((uint)inputs.Length, inputs, Marshal.SizeOf<Input>()) == inputs.Length;
    }

    public bool IsTaskbarInFront() => DockNative.ClassOf(DockNative.GetForegroundWindow()) is "Shell_TrayWnd" or "Shell_SecondaryTrayWnd";

    public bool IsInFront(string windowClass) => DockNative.ClassOf(DockNative.GetForegroundWindow()) == windowClass;

    public bool IsShown(string windowClass) =>
        TaskbarNative.FindWindowEx(0, 0, windowClass, null) is not 0 and var window && DockNative.IsWindowVisible(window) && !DockNative.IsCloaked(window);

    public PixelRect? AreaOf(string windowClass) =>
        TaskbarNative.FindWindowEx(0, 0, windowClass, null) is not 0 and var window && TaskbarNative.GetWindowRect(window, out var area)
            ? new PixelRect(area.Left, area.Top, area.Right - area.Left, area.Bottom - area.Top)
            : null;

    public void MoveTo(string windowClass, int x, int y)
    {
        if (TaskbarNative.FindWindowEx(0, 0, windowClass, null) is not 0 and var window)
            _ = SetWindowPos(window, 0, x, y, 0, 0, NoSize | NoOrder | NoActivate);
    }

    /// <summary>INPUT for a key on x64: the type, then KEYBDINPUT in a union as large as MOUSEINPUT.</summary>
    [StructLayout(LayoutKind.Explicit, Size = 40)]
    private struct Input
    {
        [FieldOffset(0)]
        public uint Type;

        [FieldOffset(8)]
        public ushort Key;

        [FieldOffset(12)]
        public uint Flags;
    }

    [DllImport("user32.dll", SetLastError = true)]
    private static extern uint SendInput(uint count, [In] Input[] inputs, int size);

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetWindowPos(nint window, nint after, int x, int y, int width, int height, uint flags);
}
