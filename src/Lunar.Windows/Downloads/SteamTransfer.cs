using System.Runtime.InteropServices;
using System.Text;
using Microsoft.Win32;
using Microsoft.Win32.SafeHandles;

namespace Lunar.Windows.Downloads;

/// <summary>
/// How much the running Steam has received over the network since it began, as Windows counts it for every process (ADR-0050, BE-83). Only that number is
/// read: nothing of the process itself, and nothing of what it receives.
/// </summary>
internal static class SteamTransfer
{
    private const uint QueryLimited = 0x1000;

    /// <summary>In bytes; null when Steam does not run or Windows does not tell.</summary>
    public static long? Read()
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(@"Software\Valve\Steam\ActiveProcess");
            return key?.GetValue("pid") is int id and > 0 ? Of(id, "steam.exe") : null;
        }
        catch (Exception ex) when (LocalFile.IsExpected(ex))
        {
            return null;
        }
    }

    /// <param name="program">The number may belong to another program by now.</param>
    internal static long? Of(int process, string program)
    {
        using var handle = OpenProcess(QueryLimited, false, process);
        if (handle.IsInvalid)
            return null;
        var path = new StringBuilder(1024);
        var length = path.Capacity;
        if (!QueryFullProcessImageName(handle, 0, path, ref length) || !string.Equals(Path.GetFileName(path.ToString()), program, StringComparison.OrdinalIgnoreCase))
            return null;
        return GetProcessIoCounters(handle, out var counters) ? (long)counters.OtherBytes : null; // neither reading nor writing a file: the network
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Counters
    {
        public ulong Reads;
        public ulong Writes;
        public ulong Others;
        public ulong ReadBytes;
        public ulong WrittenBytes;
        public ulong OtherBytes;
    }

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern SafeProcessHandle OpenProcess(uint access, [MarshalAs(UnmanagedType.Bool)] bool inherit, int process);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool QueryFullProcessImageName(SafeProcessHandle process, uint flags, StringBuilder path, ref int length);

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetProcessIoCounters(SafeProcessHandle process, out Counters counters);
}
