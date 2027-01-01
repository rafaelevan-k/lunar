using System.Diagnostics;
using System.Runtime.InteropServices;

namespace Lunar.Windows.Spike.Dock;

/// <summary>BE-70: RAM, CPU and GPU use without administrator rights, and what reading them costs.</summary>
internal static class UsageProbe
{
    internal static void Run(int seconds, int everyMs)
    {
        Check(PdhOpenQuery(null, 0, out var query));
        Check(PdhAddEnglishCounter(query, @"\Processor Information(_Total)\% Processor Utility", 0, out var utility));
        var gpuThere = PdhAddEnglishCounter(query, @"\GPU Engine(*)\Utilization Percentage", 0, out var gpu) == 0;
        Check(PdhCollectQueryData(query));
        GetSystemTimes(out var idle, out var kernel, out var user);
        var process = Process.GetCurrentProcess();
        var used = process.TotalProcessorTime;
        var wall = Stopwatch.StartNew();
        List<double> costs = [];
        Console.WriteLine("time;ram%;cpuUtility%;cpuTimes%;gpu%;perAdapter;instances");
        while (wall.Elapsed.TotalSeconds < seconds)
        {
            Thread.Sleep(everyMs);
            var clock = Stopwatch.StartNew();
            PdhCollectQueryData(query);
            var memory = new MemoryStatus { Length = (uint)Marshal.SizeOf<MemoryStatus>() };
            GlobalMemoryStatusEx(ref memory);
            PdhGetFormattedCounterValue(utility, 0x200, 0, out var cpu);
            GetSystemTimes(out var idle2, out var kernel2, out var user2);
            var total = (kernel2 - kernel) + (user2 - user);
            var times = total == 0 ? 0 : 100.0 * (total - (idle2 - idle)) / total;
            (idle, kernel, user) = (idle2, kernel2, user2);
            var engines = gpuThere ? Engines(gpu, out _) : [];
            var count = 0;
            if (gpuThere)
                Engines(gpu, out count);
            costs.Add(clock.Elapsed.TotalMilliseconds);
            var adapters = engines.GroupBy(e => e.Key.Adapter).Select(a => a.Max(e => e.Value)).OrderDescending().ToList();
            Console.WriteLine(string.Create(System.Globalization.CultureInfo.InvariantCulture,
                $"{DateTime.Now:HH:mm:ss.f};{memory.Load};{cpu.Value:0.0};{times:0.0};{(adapters.Count > 0 ? adapters[0] : -1):0.0};{string.Join('/', adapters.Select(a => a.ToString("0.0", System.Globalization.CultureInfo.InvariantCulture)))};{count}"));
        }

        process.Refresh();
        var share = 100.0 * (process.TotalProcessorTime - used).TotalMilliseconds / wall.ElapsedMilliseconds / Environment.ProcessorCount;
        Console.WriteLine(string.Create(System.Globalization.CultureInfo.InvariantCulture,
            $"cost: median {costs.Order().ElementAt(costs.Count / 2):0.00} ms, max {costs.Max():0.00} ms, {share:0.000} % of the whole processor, private memory {process.PrivateMemorySize64 / 1048576} MB"));
        PdhCloseQuery(query);
    }

    // One engine of one graphics card: the sum over all programs, as Task Manager shows each engine.
    private static unsafe Dictionary<(string Adapter, string Engine), double> Engines(nint counter, out int count)
    {
        uint size = 0;
        PdhGetFormattedCounterArray(counter, 0x200, ref size, out _, null);
        var buffer = new byte[size];
        Dictionary<(string, string), double> engines = [];
        fixed (byte* start = buffer)
        {
            if (PdhGetFormattedCounterArray(counter, 0x200, ref size, out var items, start) != 0)
            {
                count = 0;
                return engines;
            }

            count = (int)items;
            var item = (ArrayItem*)start;
            for (var i = 0; i < count; i++)
            {
                if (item[i].Value.Status > 1)
                    continue;
                // pid_1_luid_0x0_0x0_phys_0_eng_0_engtype_3D
                var name = new string(item[i].Name);
                var luid = name.IndexOf("luid_", StringComparison.Ordinal);
                var engine = name.IndexOf("_eng_", StringComparison.Ordinal);
                if (luid < 0 || engine < luid)
                    continue;
                var key = (name[luid..engine], name[engine..]);
                engines[key] = engines.GetValueOrDefault(key) + item[i].Value.Value;
            }
        }

        return engines;
    }

    private static void Check(uint status)
    {
        if (status != 0)
            throw new InvalidOperationException($"PDH 0x{status:X8}");
    }

    [StructLayout(LayoutKind.Explicit, Size = 16)]
    private struct CounterValue
    {
        [FieldOffset(0)] public uint Status;
        [FieldOffset(8)] public double Value;
    }

    [StructLayout(LayoutKind.Sequential)]
    private unsafe struct ArrayItem
    {
        public char* Name;
        public CounterValue Value;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MemoryStatus
    {
        public uint Length, Load;
        public ulong Total, Available, TotalPage, AvailablePage, TotalVirtual, AvailableVirtual, Extended;
    }

    [DllImport("pdh.dll", CharSet = CharSet.Unicode)]
    private static extern uint PdhOpenQuery(string? source, nint data, out nint query);

    [DllImport("pdh.dll", CharSet = CharSet.Unicode, EntryPoint = "PdhAddEnglishCounterW")]
    private static extern uint PdhAddEnglishCounter(nint query, string path, nint data, out nint counter);

    [DllImport("pdh.dll")]
    private static extern uint PdhCollectQueryData(nint query);

    [DllImport("pdh.dll")]
    private static extern uint PdhCloseQuery(nint query);

    [DllImport("pdh.dll")]
    private static extern uint PdhGetFormattedCounterValue(nint counter, uint format, nint type, out CounterValue value);

    [DllImport("pdh.dll", EntryPoint = "PdhGetFormattedCounterArrayW")]
    private static extern unsafe uint PdhGetFormattedCounterArray(nint counter, uint format, ref uint size, out uint count, byte* buffer);

    [DllImport("kernel32.dll")]
    private static extern bool GlobalMemoryStatusEx(ref MemoryStatus status);

    [DllImport("kernel32.dll")]
    private static extern bool GetSystemTimes(out long idle, out long kernel, out long user);
}
