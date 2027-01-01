using System.Diagnostics;
using Lunar.Application.Abstractions.System;
using Lunar.Domain.Shared;
using Lunar.Windows.Environment;
using Xunit;

namespace Lunar.Windows.IntegrationTests.Environment;

/// <summary>BE-76: the use of memory, processor and graphics card.</summary>
public sealed class WindowsPcLoadSourceTests
{
    private sealed class Counters : ILoadCounters
    {
        public Queue<ProcessorTimes?> Times { get; } = [];
        public double? Load { get; set; } = 41;
        public double? Card { get; set; } = 7;
        public int Reads { get; private set; }
        public bool IsClosed { get; private set; }

        public double? Memory() => Load;

        public ProcessorTimes? Processor()
        {
            Reads++;
            return Times.Count > 0 ? Times.Dequeue() : null;
        }

        public double? Graphics() => Card;

        public void Dispose() => IsClosed = true;
    }

    /// <summary>One timer, fired by hand.</summary>
    private sealed class HandTime : TimeProvider
    {
        private readonly List<HandTimer> _timers = [];

        public TimeSpan? Waiting => _timers.LastOrDefault(t => t.Due is not null)?.Due;

        public void Fire()
        {
            foreach (var timer in _timers.Where(t => t.Due is not null).ToList())
                timer.Fire();
        }

        public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period)
        {
            var timer = new HandTimer(() => callback(state));
            _timers.Add(timer);
            return timer;
        }

        private sealed class HandTimer(Action callback) : ITimer
        {
            public TimeSpan? Due { get; private set; }

            public void Fire()
            {
                Due = null;
                callback();
            }

            public bool Change(TimeSpan dueTime, TimeSpan period)
            {
                Due = dueTime == Timeout.InfiniteTimeSpan ? null : dueTime;
                return true;
            }

            public void Dispose() => Due = null;

            public ValueTask DisposeAsync()
            {
                Dispose();
                return ValueTask.CompletedTask;
            }
        }
    }

    [Fact]
    public void TellsTheUseBetweenTwoReadingsEveryTwoSeconds()
    {
        var counters = new Counters();
        foreach (var times in new ProcessorTimes?[] { new(100, 200), new(150, 400), new(150, 500) })
            counters.Times.Enqueue(times);
        var time = new HandTime();
        using var source = new WindowsPcLoadSource(() => counters, time);
        List<PcLoad> seen = [];
        source.Changed += seen.Add;
        Assert.Null(time.Waiting); // nothing before the start
        Assert.True(source.Start().IsSuccess);
        Assert.True(source.Start().IsSuccess);
        time.Fire();
        Assert.Empty(seen); // a share needs two readings
        Assert.Equal(TimeSpan.FromMilliseconds(500), time.Waiting);
        time.Fire();
        Assert.Equal(TimeSpan.FromSeconds(2), time.Waiting);
        time.Fire();
        Assert.Equal([new PcLoad(41, 75, 7), new PcLoad(41, 100, 7)], seen);
    }

    [Fact]
    public void WhatWindowsDoesNotTellIsNotZero()
    {
        var counters = new Counters { Load = null, Card = null };
        var time = new HandTime();
        using var source = new WindowsPcLoadSource(() => counters, time);
        List<PcLoad> seen = [];
        source.Changed += seen.Add;
        source.Start();
        time.Fire();
        time.Fire();
        Assert.Equal([new PcLoad(null, null, null)], seen);
    }

    [Fact]
    public void AfterTheStopNothingIsReadAndTheCountersAreClosed()
    {
        List<Counters> opened = [];
        var time = new HandTime();
        var source = new WindowsPcLoadSource(() =>
        {
            opened.Add(new Counters());
            return opened[^1];
        }, time);
        var seen = 0;
        source.Changed += _ => seen++;
        source.Start();
        time.Fire();
        time.Fire();
        source.Stop();
        time.Fire();
        Assert.Null(time.Waiting);
        Assert.Equal((1, 2, true), (seen, opened[0].Reads, opened[0].IsClosed));

        source.Start();
        time.Fire();
        Assert.Equal(2, opened.Count);
        source.Dispose();
        time.Fire();
        Assert.True(opened[1].IsClosed);
        Assert.Equal(ErrorCode.InvalidInput, source.Start().Error!.Code);
    }

    [Fact]
    public void AFailingListenerDoesNotEndTheReading()
    {
        var time = new HandTime();
        using var source = new WindowsPcLoadSource(() => new Counters(), time);
        source.Changed += _ => throw new InvalidOperationException();
        source.Start();
        time.Fire();
        time.Fire();
        Assert.NotNull(time.Waiting);
    }

    /// <summary>The real PC: all values are possible ones, and a busy processor is seen.</summary>
    [Fact]
    public void ReadsThisPc()
    {
        using var source = new WindowsPcLoadSource();
        List<PcLoad> seen = [];
        using var two = new CountdownEvent(2);
        source.Changed += load =>
        {
            lock (seen)
                seen.Add(load);
            if (!two.IsSet)
                two.Signal();
        };
        using var stop = new CancellationTokenSource();
        var work = Enumerable.Range(0, System.Environment.ProcessorCount).Select(_ => new Thread(() =>
        {
            while (!stop.IsCancellationRequested)
                Thread.SpinWait(1000);
        })
        { IsBackground = true }).ToArray();
        foreach (var thread in work)
            thread.Start();
        source.Start();
        Assert.True(two.Wait(TimeSpan.FromSeconds(20), TestContext.Current.CancellationToken));
        stop.Cancel();
        foreach (var thread in work)
            thread.Join();
        PcLoad last;
        lock (seen)
            last = seen[^1];
        TestContext.Current.TestOutputHelper?.WriteLine($"{last}");
        Assert.InRange(last.Memory ?? -1, 1, 100);
        Assert.InRange(last.Processor ?? -1, 60, 100);
        Assert.InRange(last.Graphics ?? 0, 0, 100); // a server may have no graphics card
    }

    /// <summary>Prints what Lunar reads, to compare with Task Manager, and what it costs. LUNAR_MEASURE_DIR=&lt;folder&gt;.</summary>
    [Fact]
    public void MeasuresTheCost()
    {
        var folder = System.Environment.GetEnvironmentVariable("LUNAR_MEASURE_DIR");
        if (string.IsNullOrEmpty(folder))
            Assert.Skip("Runs for twenty seconds; set LUNAR_MEASURE_DIR.");
        Directory.CreateDirectory(folder);
        using var source = new WindowsPcLoadSource();
        List<string> lines = [];
        source.Changed += load =>
        {
            lock (lines)
                lines.Add(FormattableString.Invariant($"memory {load.Memory:0} %, processor {load.Processor:0.0} %, graphics {load.Graphics:0.0} %"));
        };
        source.Start();
        Thread.Sleep(3000);
        using var process = Process.GetCurrentProcess();
        var used = process.TotalProcessorTime;
        Thread.Sleep(20000);
        process.Refresh();
        var share = (process.TotalProcessorTime - used).TotalMilliseconds / 20000 / System.Environment.ProcessorCount * 100;
        source.Stop();
        lock (lines)
            File.WriteAllLines(Path.Combine(folder, "load.txt"), [.. lines, FormattableString.Invariant($"cost {share:0.000} % of the processor")]);
    }
}
