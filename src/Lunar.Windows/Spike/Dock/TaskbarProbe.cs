using System.Diagnostics;
using System.Runtime.InteropServices;

namespace Lunar.Windows.Spike.Dock;

/// <summary>
/// BE-69: put the taskbar away and bring it back, with the one documented message for it (SHAppBarMessage) and, as a second way, by hiding its windows.
/// A guard process puts it back when the process that took it away was ended by force.
/// </summary>
internal static class TaskbarProbe
{
    private const uint GetState = 4;
    private const uint SetState = 10;
    private const int AutoHide = 1;

    internal static string Describe()
    {
        var work = new Rect();
        SystemParametersInfo(0x30, 0, ref work, 0);
        var bars = Bars().Select(h =>
        {
            GetWindowRect(h, out var r);
            return $"{(IsWindowVisible(h) ? "shown" : "hidden")} {r.Left},{r.Top},{r.Right},{r.Bottom}";
        });
        return $"{DateTime.Now:HH:mm:ss.fff} autohide={(State() & AutoHide) != 0} work={work.Left},{work.Top},{work.Right},{work.Bottom} bars=[{string.Join(" | ", bars)}]";
    }

    internal static async Task HoldAsync(string how, double seconds)
    {
        var before = State();
        Console.WriteLine("before  " + Describe());
        using var guard = Process.Start(new ProcessStartInfo(Environment.ProcessPath!, ["taskbar", "guard", Environment.ProcessId.ToString(System.Globalization.CultureInfo.InvariantCulture)])
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            Environment = { ["LUNAR_TASKBAR_BEFORE"] = before.ToString(System.Globalization.CultureInfo.InvariantCulture) }
        });
        var clock = Stopwatch.StartNew();
        Hide(how);
        Console.WriteLine($"call    {clock.Elapsed.TotalMilliseconds:0.0} ms");
        for (var i = 0; i < 6; i++)
        {
            await Task.Delay(250);
            Console.WriteLine("away    " + Describe());
        }

        var end = clock.Elapsed + TimeSpan.FromSeconds(seconds);
        var last = "";
        while (clock.Elapsed < end)
        {
            await Task.Delay(100);
            var now = Describe()[13..];
            if (now != last)
                Console.WriteLine("change  " + Describe());
            last = now;
        }

        Restore(before);
        await Task.Delay(600);
        Console.WriteLine("after   " + Describe());
    }

    /// <summary>Waits for the other process, however it ends, and puts the taskbar back as it was.</summary>
    internal static void Guard(int parent)
    {
        var before = int.Parse(Environment.GetEnvironmentVariable("LUNAR_TASKBAR_BEFORE")!, System.Globalization.CultureInfo.InvariantCulture);
        try
        {
            using var process = Process.GetProcessById(parent);
            process.WaitForExit();
        }
        catch (ArgumentException)
        {
            // It has already ended.
        }

        Restore(before);
    }

    private static void Hide(string how)
    {
        Change(State() | AutoHide);
        if (how == "window")
        {
            Thread.Sleep(900); // Explorer slides it away first and would show it again
            foreach (var bar in Bars())
                ShowWindow(bar, 0);
        }
    }

    private static void Restore(int before)
    {
        foreach (var bar in Bars())
            ShowWindow(bar, 8);
        Change(before);
    }

    private static List<nint> Bars()
    {
        List<nint> bars = [];
        if (FindWindowEx(0, 0, "Shell_TrayWnd", null) is not 0 and var first)
            bars.Add(first);
        for (var other = FindWindowEx(0, 0, "Shell_SecondaryTrayWnd", null); other != 0; other = FindWindowEx(0, other, "Shell_SecondaryTrayWnd", null))
            bars.Add(other);
        return bars;
    }

    private static int State()
    {
        var data = new AppBarData { Size = (uint)Marshal.SizeOf<AppBarData>() };
        return (int)SHAppBarMessage(GetState, ref data);
    }

    private static void Change(int state)
    {
        var data = new AppBarData { Size = (uint)Marshal.SizeOf<AppBarData>(), Window = FindWindowEx(0, 0, "Shell_TrayWnd", null), Param = state };
        SHAppBarMessage(SetState, ref data);
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct Rect
    {
        public int Left, Top, Right, Bottom;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct AppBarData
    {
        public uint Size;
        public nint Window;
        public uint Callback;
        public uint Edge;
        public Rect Area;
        public nint Param;
    }

    [DllImport("shell32.dll")]
    private static extern nuint SHAppBarMessage(uint message, ref AppBarData data);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern nint FindWindowEx(nint parent, nint after, string name, string? title);

    [DllImport("user32.dll")]
    private static extern bool ShowWindow(nint window, int how);

    [DllImport("user32.dll")]
    private static extern bool IsWindowVisible(nint window);

    [DllImport("user32.dll")]
    private static extern bool GetWindowRect(nint window, out Rect area);

    [DllImport("user32.dll")]
    private static extern bool SystemParametersInfo(uint action, uint param, ref Rect area, uint change);
}
