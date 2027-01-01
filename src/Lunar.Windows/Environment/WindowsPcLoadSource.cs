using System.Runtime.InteropServices;
using Lunar.Application.Abstractions.Diagnostics;
using Lunar.Application.Abstractions.System;
using Lunar.Domain.Shared;

namespace Lunar.Windows.Environment;

/// <summary><see cref="IPcLoadSource"/> over the times and counters of Windows, without administrator rights (BE-70).</summary>
public sealed class WindowsPcLoadSource : IPcLoadSource
{
    private static readonly TimeSpan First = TimeSpan.FromMilliseconds(500);
    private static readonly TimeSpan Every = TimeSpan.FromSeconds(2);

    private readonly Func<ILoadCounters> _open;
    private readonly TimeProvider _time;
    private readonly IDiagnosticLog? _log;
    private readonly Lock _gate = new(); // which reader is the current one
    private readonly Lock _raising = new(); // one reading at a time
    private Reader? _reader;
    private bool _disposed;

    public WindowsPcLoadSource(IDiagnosticLog? log = null)
        : this(static () => new WindowsLoadCounters(), TimeProvider.System, log)
    {
    }

    internal WindowsPcLoadSource(Func<ILoadCounters> open, TimeProvider time, IDiagnosticLog? log = null)
    {
        _open = open;
        _time = time;
        _log = log;
    }

    public event Action<PcLoad>? Changed;

    public Result Start()
    {
        lock (_gate)
        {
            if (_disposed)
                return Result.Failure(new OperationError(ErrorCode.InvalidInput, "The reading of the PC is closed."));
            _reader ??= new Reader(this);
            return Result.Success();
        }
    }

    public void Stop()
    {
        lock (_gate)
        {
            _reader?.Dispose();
            _reader = null;
        }
    }

    public void Dispose()
    {
        lock (_gate)
            _disposed = true;
        Stop();
    }

    private void Raise(Reader from, PcLoad load)
    {
        lock (_gate)
        {
            if (_reader != from)
                return;
        }

        try
        {
            Changed?.Invoke(load);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            _log?.Write(new DiagnosticEvent(DiagnosticLevel.Error, "load.handler.failed", "Load", "Notify", ErrorCode.Unexpected, ExceptionType: ex.GetType()));
        }
    }

    /// <summary>One start. The counters are opened, read and closed on the timer's threads only, because the first read takes up to 50 ms.</summary>
    private sealed class Reader : IDisposable
    {
        private readonly WindowsPcLoadSource _owner;
        private readonly ITimer _timer;
        private ILoadCounters? _counters;
        private ProcessorTimes? _before;
        private volatile bool _ended;

        public Reader(WindowsPcLoadSource owner)
        {
            _owner = owner;
            _timer = owner._time.CreateTimer(static state => ((Reader)state!).Read(), this, Timeout.InfiniteTimeSpan, Timeout.InfiniteTimeSpan);
            Next(TimeSpan.Zero);
        }

        public void Dispose()
        {
            _ended = true;
            Next(TimeSpan.Zero); // closes the counters
        }

        private void Next(TimeSpan after) => _timer.Change(after, Timeout.InfiniteTimeSpan);

        private void Read()
        {
            lock (_owner._raising)
            {
                if (_ended)
                {
                    _counters?.Dispose();
                    _counters = null;
                    _timer.Dispose();
                    return;
                }

                var first = _counters is null;
                _counters ??= _owner._open();
                var times = _counters.Processor();
                var graphics = _counters.Graphics();
                if (!first)
                    _owner.Raise(this, new PcLoad(_counters.Memory(), Busy(_before, times), graphics));
                _before = times;
                if (!_ended)
                    Next(first ? First : Every);
            }
        }

        private static double? Busy(ProcessorTimes? before, ProcessorTimes? now)
        {
            if (before is not { } b || now is not { } n || n.All <= b.All)
                return null;
            return Math.Clamp(100 * (1 - ((double)(n.Idle - b.Idle) / (n.All - b.All))), 0, 100);
        }
    }
}

/// <summary>Times of all processors together since Windows started.</summary>
internal readonly record struct ProcessorTimes(long Idle, long All);

/// <summary>The Windows calls behind <see cref="WindowsPcLoadSource"/>; null for what Windows does not tell.</summary>
internal interface ILoadCounters : IDisposable
{
    double? Memory();

    ProcessorTimes? Processor();

    /// <summary>The use since the call before; null the first time.</summary>
    double? Graphics();
}

internal sealed class WindowsLoadCounters : ILoadCounters
{
    private const uint AsDouble = 0x200;
    private const uint MoreData = 0x800007D2;

    private nint _query;
    private readonly nint _graphics;
    private nint _buffer;
    private int _size;

    public WindowsLoadCounters()
    {
        if (PdhOpenQuery(null, 0, out _query) != 0)
            _query = 0;
        else if (PdhAddEnglishCounter(_query, @"\GPU Engine(*)\Utilization Percentage", 0, out _graphics) != 0)
            Dispose(); // no graphics card that Windows counts
    }

    public double? Memory()
    {
        var status = new MemoryStatus { Length = (uint)Marshal.SizeOf<MemoryStatus>() };
        return GlobalMemoryStatusEx(ref status) ? status.Load : null;
    }

    public ProcessorTimes? Processor() =>
        GetSystemTimes(out var idle, out var kernel, out var user) ? new ProcessorTimes(idle, kernel + user) : null; // the kernel's time has the idle time in it

    public double? Graphics()
    {
        if (_query == 0 || PdhCollectQueryData(_query) != 0)
            return null;
        while (true)
        {
            var size = (uint)_size;
            var result = PdhGetFormattedCounterArray(_graphics, AsDouble, ref size, out var count, _buffer);
            if (result == 0)
                return Busiest(_buffer, (int)count);
            if (result != MoreData || size <= _size)
                return null; // also the first time: a share needs two readings
            Marshal.FreeHGlobal(_buffer);
            _size = (int)(size + (size / 4));
            _buffer = Marshal.AllocHGlobal(_size);
        }
    }

    public void Dispose()
    {
        if (_query != 0)
            _ = PdhCloseQuery(_query);
        _query = 0;
        Marshal.FreeHGlobal(_buffer);
        _buffer = 0;
        _size = 0;
    }

    // Each row is one engine (drawing, video, copying) of one card for one program. One engine counts all programs together; the busiest one is the load.
    private static double? Busiest(nint rows, int count)
    {
        Dictionary<string, double> engines = [];
        for (var i = 0; i < count; i++)
        {
            var row = Marshal.PtrToStructure<ArrayItem>(rows + (i * Marshal.SizeOf<ArrayItem>()));
            // pid_1_luid_0x0_0x0_phys_0_eng_0_engtype_3D
            if (row.Status > 1 || Marshal.PtrToStringUni(row.Name) is not { } name || name.IndexOf("luid_", StringComparison.Ordinal) is not (>= 0 and var card))
                continue;
            var engine = name[card..];
            engines[engine] = engines.GetValueOrDefault(engine) + row.Value;
        }

        return engines.Count == 0 ? null : Math.Clamp(engines.Values.Max(), 0, 100);
    }

    [StructLayout(LayoutKind.Explicit, Size = 24)]
    private struct ArrayItem
    {
        [FieldOffset(0)]
        public nint Name;

        [FieldOffset(8)]
        public uint Status;

        [FieldOffset(16)]
        public double Value;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MemoryStatus
    {
        public uint Length, Load;
        public ulong Total, Available, TotalPage, AvailablePage, TotalVirtual, AvailableVirtual, Extended;
    }

    [DllImport("pdh.dll", CharSet = CharSet.Unicode, EntryPoint = "PdhOpenQueryW")]
    private static extern uint PdhOpenQuery(string? source, nint data, out nint query);

    [DllImport("pdh.dll", CharSet = CharSet.Unicode, EntryPoint = "PdhAddEnglishCounterW")]
    private static extern uint PdhAddEnglishCounter(nint query, string path, nint data, out nint counter);

    [DllImport("pdh.dll")]
    private static extern uint PdhCollectQueryData(nint query);

    [DllImport("pdh.dll")]
    private static extern uint PdhCloseQuery(nint query);

    [DllImport("pdh.dll", EntryPoint = "PdhGetFormattedCounterArrayW")]
    private static extern uint PdhGetFormattedCounterArray(nint counter, uint format, ref uint size, out uint count, nint buffer);

    [DllImport("kernel32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GlobalMemoryStatusEx(ref MemoryStatus status);

    [DllImport("kernel32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetSystemTimes(out long idle, out long kernel, out long user);
}
