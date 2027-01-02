using System.Runtime.InteropServices;
using Lunar.Application.Abstractions.Diagnostics;
using Lunar.Application.Abstractions.Shell;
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
    private static readonly TimeSpan Step = TimeSpan.FromMilliseconds(40);
    private static readonly TimeSpan Patience = TimeSpan.FromMilliseconds(900);

    private readonly IShellKeys _keys;
    private readonly IDiagnosticLog? _log;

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

    public async Task<Result> ToggleTrayIconsAsync(CancellationToken ct)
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
                    return Result.Success();
                }

                return Failed("CloseTrayIcons", "Windows did not close the tray icons.");
            }

            // Win+B puts the keyboard on the arrow beside the tray icons. Enter is pressed only once it is really there, never into another app.
            if (_keys.Press([Win, LetterB])
                && await UntilAsync(_keys.IsTaskbarInFront, ct).ConfigureAwait(false)
                && _keys.Press([Enter])
                && await UntilAsync(() => _keys.IsShown(TrayPanel), ct).ConfigureAwait(false))
            {
                return Result.Success();
            }

            return Failed("OpenTrayIcons", "Windows did not open the tray icons.");
        }
        catch (OperationCanceledException)
        {
            return Result.Cancelled();
        }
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
}

internal sealed class User32ShellKeys : IShellKeys
{
    private const uint Keyboard = 1;
    private const uint KeyUp = 2;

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
}
