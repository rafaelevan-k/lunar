using Lunar.Application.Abstractions.System;
using Lunar.Domain.Shared;
using Lunar.Windows.Power;
using Xunit;

namespace Lunar.Windows.IntegrationTests.Power;

// BE-60: the battery through a replaced native layer, and once through the real one. Nothing changes a power setting.
public sealed class WindowsPowerSourceTests
{
    private sealed class Native : IPowerNative
    {
        private readonly Dictionary<nint, PowerCallback> _callbacks = [];
        private nint _next;

        public SystemPower Power = new() { AcLineStatus = 0, BatteryFlag = 1, BatteryLifePercent = 50 };

        public int RefuseAfter { get; set; } = int.MaxValue;

        public int Registered => _callbacks.Count;

        public nint Register(PowerCallback changed, Guid setting)
        {
            if (_next >= RefuseAfter)
                return 0;
            _callbacks[++_next] = changed;
            changed(0, 0, 0); // as Windows does
            return _next;
        }

        public void Unregister(nint registration) => Assert.True(_callbacks.Remove(registration));

        public bool TryRead(out SystemPower power)
        {
            power = Power;
            return power.SystemStatusFlag != 99;
        }

        public void Notify()
        {
            foreach (var callback in _callbacks.Values.ToList())
                callback(0, 0, 0);
        }
    }

    [Fact]
    public void TheFirstReadingComesAtOnceAndEachChangeOnce()
    {
        var native = new Native();
        using var source = new WindowsPowerSource(native);
        var seen = new List<PowerReading>();
        source.Changed += seen.Add;
        Assert.True(source.Start().IsSuccess);
        Assert.True(source.Start().IsSuccess);
        Assert.Equal(2, native.Registered);
        native.Power.BatteryLifePercent = 49;
        native.Notify();
        native.Power.AcLineStatus = 1;
        native.Notify();
        Assert.Equal([new(false, 50), new(false, 49), new(true, 49)], seen);

        source.Stop();
        Assert.Equal(0, native.Registered);
        native.Notify();
        source.Start();
        Assert.Equal(new PowerReading(true, 49), seen[^1]); // a new start reads again
        Assert.Equal(4, seen.Count);

        source.Dispose();
        Assert.Equal(0, native.Registered);
        Assert.Equal(ErrorCode.InvalidInput, source.Start().Error!.Code);
    }

    [Theory]
    [InlineData(1, 128, 255, 0)] // a desktop PC
    [InlineData(1, 255, 50, 0)]
    [InlineData(255, 1, 50, 0)]
    [InlineData(0, 1, 255, 0)]
    [InlineData(0, 1, 50, 99)] // Windows does not answer
    public void WithoutABatteryOrAnAnswerNothingIsReported(byte ac, byte flag, byte percent, byte status)
    {
        var native = new Native { Power = new SystemPower { AcLineStatus = ac, BatteryFlag = flag, BatteryLifePercent = percent, SystemStatusFlag = status } };
        using var source = new WindowsPowerSource(native);
        source.Changed += _ => Assert.Fail("There is nothing to report.");
        Assert.True(source.Start().IsSuccess);
        native.Notify();
    }

    [Fact]
    public void ARefusalIsAFailureAndLeavesNothingBehind()
    {
        var native = new Native { RefuseAfter = 1 };
        using var source = new WindowsPowerSource(native);
        Assert.Equal(ErrorCode.IoFailure, source.Start().Error!.Code);
        Assert.Equal(0, native.Registered);
    }

    [Fact]
    public void AHandlerThatThrowsStopsNothing()
    {
        var native = new Native();
        using var source = new WindowsPowerSource(native);
        var calls = 0;
        source.Changed += _ =>
        {
            calls++;
            throw new InvalidOperationException();
        };
        Assert.True(source.Start().IsSuccess);
        native.Power.BatteryLifePercent = 10;
        native.Notify();
        Assert.Equal(2, calls);
    }

    [Fact]
    public async Task TheRealWindowsReportsTheBatteryOfThisPc()
    {
        Assert.True(new WindowsPowerNative().TryRead(out var power));
        using var source = new WindowsPowerSource();
        var first = new TaskCompletionSource<PowerReading>(TaskCreationOptions.RunContinuationsAsynchronously);
        source.Changed += reading => first.TrySetResult(reading);
        Assert.True(source.Start().IsSuccess);
        if ((power.BatteryFlag & 128) != 0 || power.BatteryFlag == 255 || power.BatteryLifePercent > 100)
            Assert.Skip("This PC has no battery.");

        var seen = await first.Task.WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);
        Assert.Equal(power.AcLineStatus == 1, seen.OnCharger);
        Assert.InRange(seen.Percent, power.BatteryLifePercent - 1, power.BatteryLifePercent + 1);
        for (var i = 0; i < 20; i++)
        {
            source.Stop();
            Assert.True(source.Start().IsSuccess);
        }
    }
}
