using System.Runtime.InteropServices;
using Lunar.Application.Abstractions.Shell;

namespace Lunar.Windows.Shell;

/// <summary><see cref="IForegroundReturn"/> with <c>GetForegroundWindow</c> and <c>SetForegroundWindow</c> (FE-45, ADR-0032).</summary>
public sealed class WindowsForegroundReturn : IForegroundReturn
{
    private nint _window;
    private uint _thread;

    public void Remember()
    {
        _window = GetForegroundWindow();
        _thread = _window == 0 ? 0 : GetWindowThreadProcessId(_window, out _);
    }

    public void Forget() => _window = 0;

    public bool Return()
    {
        var window = _window;
        _window = 0;

        // A handle can be reused after its window is gone, so the thread that owned it must still own it. A gone window has no thread.
        return window != 0
            && GetWindowThreadProcessId(window, out _) == _thread
            && _thread != 0
            && IsWindowVisible(window)
            && !IsIconic(window)
            && SetForegroundWindow(window);
    }

    [DllImport("user32.dll")]
    private static extern nint GetForegroundWindow();

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetForegroundWindow(nint window);

    [DllImport("user32.dll")]
    private static extern uint GetWindowThreadProcessId(nint window, out uint process);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool IsWindowVisible(nint window);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool IsIconic(nint window);
}
