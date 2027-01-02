using System.Diagnostics;
using Lunar.Application.Abstractions.Diagnostics;
using Lunar.Application.Abstractions.Shell;
using Lunar.Application.Shell.Models;
using Lunar.Domain.Shared;

namespace Lunar.Windows.Capture;

/// <summary>
/// <see cref="IScreenBackdrop"/> from the windows that are behind Lunar (ADR-0049, ADR-0051). One thread a watch copies the part, halves it, and only when it
/// is another picture than before makes it soft and hands it on. 30 looks a second while something moves, 8 while nothing does.
/// </summary>
/// <param name="leavesOut">The windows that are not behind the glass; null for all of this process.</param>
public sealed class ScreenBackdrop(IDiagnosticLog? log = null, Func<nint, bool>? leavesOut = null) : IScreenBackdrop
{
    public IBackdropWatch Watch(Action<BackdropPicture> changed)
    {
        ArgumentNullException.ThrowIfNull(changed);
        return new BackdropWatch(changed, () => new WindowsBehind(leavesOut ?? WindowsBehind.IsOwn), log);
    }
}

/// <summary>Copies a part of the screen; made and used on one thread.</summary>
internal interface IScreenCopy : IDisposable
{
    /// <summary>Fills <paramref name="pixels"/>, width times height of this part; false when Windows does not allow it now, as on a locked PC.</summary>
    bool Copy(PixelRect area, int[] pixels);
}

internal sealed class BackdropWatch : IBackdropWatch
{
    internal static readonly TimeSpan Busy = TimeSpan.FromMilliseconds(33);
    internal static readonly TimeSpan Quiet = TimeSpan.FromMilliseconds(125);
    private static readonly TimeSpan BusyFor = TimeSpan.FromMilliseconds(600);

    private readonly Action<BackdropPicture> _changed;
    private readonly Func<IScreenCopy> _open;
    private readonly IDiagnosticLog? _log;
    private readonly AutoResetEvent _wake = new(false);
    private readonly Lock _gate = new();
    private Thread? _thread;
    private (PixelRect Area, int Blur)? _wanted;
    private bool _again;
    private bool _disposed;

    public BackdropWatch(Action<BackdropPicture> changed, Func<IScreenCopy> open, IDiagnosticLog? log)
    {
        _changed = changed;
        _open = open;
        _log = log;
    }

    /// <summary>How often the screen was read; for tests.</summary>
    internal int Looks { get; private set; }

    public void Look(PixelRect area, int blur)
    {
        ArgumentNullException.ThrowIfNull(area);
        ArgumentOutOfRangeException.ThrowIfNegative(blur);
        lock (_gate)
        {
            if (_disposed)
                return;
            _wanted = area is { Width: > 1, Height: > 1 } ? (area, blur) : null;
            _again = true;
            if (_thread is null && _wanted is not null)
            {
                _thread = new Thread(Run) { IsBackground = true, Name = "Lunar.Glass", Priority = ThreadPriority.BelowNormal };
                _thread.Start();
            }

            _wake.Set();
        }
    }

    public void Pause()
    {
        lock (_gate)
            _wanted = null;
    }

    public void Dispose()
    {
        lock (_gate)
        {
            if (_disposed)
                return;
            _disposed = true;
            _wanted = null;
            if (_thread is null)
                _wake.Dispose();
            else
                _wake.Set(); // its thread ends and disposes it
        }
    }

    private void Run()
    {
        IScreenCopy? copy = null;
        PixelRect? area = null;
        int[] full = [], half = [], before = [], work = [];
        var w = 0;
        var h = 0;
        var clock = Stopwatch.StartNew();
        var movedAt = TimeSpan.Zero;
        try
        {
            while (true)
            {
                (PixelRect Area, int Blur)? wanted;
                bool again;
                lock (_gate)
                {
                    if (_disposed)
                        return;
                    wanted = _wanted;
                    again = _again;
                    _again = false;
                }

                if (wanted is not { } now)
                {
                    copy?.Dispose();
                    copy = null;
                    area = null;
                    _wake.WaitOne();
                    continue;
                }

                copy ??= _open();
                if (area != now.Area)
                {
                    area = now.Area;
                    (w, h) = (now.Area.Width / 2, now.Area.Height / 2);
                    full = new int[now.Area.Width * now.Area.Height];
                    half = new int[w * h];
                    before = new int[w * h];
                    work = new int[w * h];
                    again = true;
                }

                if (copy.Copy(now.Area, full))
                {
                    Looks++;
                    Soften.Halve(full, now.Area.Width, half, w, h);
                    if (again || !half.AsSpan().SequenceEqual(before))
                    {
                        half.CopyTo(before, 0);
                        Soften.Blur(half, work, w, h, now.Blur);
                        movedAt = clock.Elapsed;
                        _changed(new BackdropPicture(now.Area, w, h, [.. half]));
                    }
                }
                else if (again)
                {
                    lock (_gate)
                        _again = true; // the promised picture comes as soon as Windows allows it
                }

                _wake.WaitOne(clock.Elapsed - movedAt < BusyFor ? Busy : Quiet);
            }
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            _log?.Write(new DiagnosticEvent(DiagnosticLevel.Error, "glass.watch.failed", "ScreenBackdrop", "Watch", ErrorCode.Unexpected, ExceptionType: ex.GetType()));
        }
        finally
        {
            copy?.Dispose();
            lock (_gate)
            {
                _disposed = true;
                _wake.Dispose();
            }
        }
    }
}

/// <summary>Halving and a soft blur of 32-bit pictures. Pure.</summary>
internal static class Soften
{
    public static void Halve(int[] from, int stride, int[] to, int w, int h)
    {
        for (var y = 0; y < h; y++)
        {
            var a = from.AsSpan(y * 2 * stride, w * 2);
            var b = from.AsSpan(((y * 2) + 1) * stride, w * 2);
            var t = to.AsSpan(y * w, w);
            for (var x = 0; x < t.Length; x++)
                t[x] = Mean(Mean(a[2 * x], a[(2 * x) + 1]), Mean(b[2 * x], b[(2 * x) + 1]));
        }
    }

    /// <summary>Two box blurs in each direction, which look like a soft bell curve. The result is in <paramref name="picture"/>.</summary>
    public static void Blur(int[] picture, int[] work, int w, int h, int radius)
    {
        if (radius <= 0)
            return;
        for (var pass = 0; pass < 2; pass++)
        {
            Box(picture, work, w, h, radius, 1, w);
            Box(work, picture, h, w, radius, w, 1);
        }
    }

    // All four bytes at once; the lowest bits that both have are kept.
    private static int Mean(int a, int b) => (int)((((uint)a & 0xFEFEFEFE) >> 1) + (((uint)b & 0xFEFEFEFE) >> 1) + ((uint)a & (uint)b & 0x01010101));

    private static void Box(int[] from, int[] to, int length, int lines, int radius, int step, int next)
    {
        var size = (2 * radius) + 1;
        for (var line = 0; line < lines; line++)
        {
            var start = line * next;
            int r = 0, g = 0, b = 0;
            for (var i = -radius; i <= radius; i++)
            {
                var c = from[start + (Math.Clamp(i, 0, length - 1) * step)];
                r += (c >> 16) & 255;
                g += (c >> 8) & 255;
                b += c & 255;
            }

            for (var i = 0; i < length; i++)
            {
                to[start + (i * step)] = (r / size << 16) | (g / size << 8) | (b / size);
                var into = from[start + (Math.Min(i + radius + 1, length - 1) * step)];
                var outOf = from[start + (Math.Max(i - radius, 0) * step)];
                r += ((into >> 16) & 255) - ((outOf >> 16) & 255);
                g += ((into >> 8) & 255) - ((outOf >> 8) & 255);
                b += (into & 255) - (outOf & 255);
            }
        }
    }
}
