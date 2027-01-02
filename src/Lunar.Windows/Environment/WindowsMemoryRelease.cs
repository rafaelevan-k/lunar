using System.Runtime.InteropServices;
using Lunar.Application.Abstractions.System;

namespace Lunar.Windows.Environment;

/// <summary><see cref="IMemoryRelease"/> through the process status API, for this process only.</summary>
public sealed class WindowsMemoryRelease : IMemoryRelease
{
    public void Release() => K32EmptyWorkingSet(GetCurrentProcess());

    [DllImport("kernel32.dll")]
    private static extern nint GetCurrentProcess();

    [DllImport("kernel32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool K32EmptyWorkingSet(nint process);
}
