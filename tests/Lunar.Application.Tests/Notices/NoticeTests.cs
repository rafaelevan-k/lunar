using Lunar.Application.Abstractions.Diagnostics;
using Lunar.Application.Abstractions.System;
using Lunar.Application.Notices;
using Lunar.Domain.Shared;
using Xunit;

namespace Lunar.Application.Tests.Notices;

// BE-60, ADR-0038: which events give a short notice.
public sealed class NoticeTests
{
    private sealed class Clock : TimeProvider
    {
        public DateTimeOffset Now { get; set; } = new(2027, 1, 1, 0, 0, 0, TimeSpan.Zero);

        public override DateTimeOffset GetUtcNow() => Now;
    }

    private sealed class Power(bool works = true) : IPowerSource
    {
        public int Starts { get; private set; }

        public int Stops { get; private set; }

        public bool Listening { get; private set; }

        public event Action<PowerReading>? Changed;

        public Result Start()
        {
            Starts++;
            Listening = works;
            return works ? Result.Success() : Result.Failure(new OperationError(ErrorCode.IoFailure, "no"));
        }

        public void Stop()
        {
            Stops++;
            Listening = false;
        }

        public void Say(bool charger, int percent) => Changed?.Invoke(new PowerReading(charger, percent));

        public void Dispose() => Assert.Fail("The monitor does not own its sources.");
    }

    private sealed class Bluetooth : IBluetoothConnections
    {
        public bool Listening { get; private set; }

        public event Action<string?>? Connected;

        public Result Start()
        {
            Listening = true;
            return Result.Success();
        }

        public void Stop() => Listening = false;

        public void Say(string? name) => Connected?.Invoke(name);

        public void Dispose() => Assert.Fail("The monitor does not own its sources.");
    }

    private sealed class Log : IDiagnosticLog
    {
        public List<DiagnosticEvent> Events { get; } = [];

        public void Write(DiagnosticEvent diagnosticEvent) => Events.Add(diagnosticEvent);
    }

    private static List<int> Warnings(PowerNotices rules, params (bool Charger, int Percent)[] readings) =>
        [.. readings.Select(r => rules.Next(new PowerReading(r.Charger, r.Percent))).OfType<Notice>().Where(n => n.Kind == NoticeKind.BatteryLow).Select(n => n.Percent!.Value)];

    [Fact]
    public void TheBatteryWarnsOnceAtEachMarkUntilTheChargerIsBack()
    {
        var rules = new PowerNotices();
        Assert.Equal([20, 10], Warnings(rules, (false, 30), (false, 21), (false, 20), (false, 19), (false, 21), (false, 20), (false, 10), (false, 9), (false, 1)));
        Assert.Equal([20], Warnings(rules, (true, 5), (true, 40), (false, 40), (false, 20)));
    }

    [Fact]
    public void AJumpPastBothMarksWarnsOnce() => Assert.Equal([8], Warnings(new PowerNotices(), (false, 40), (false, 8), (false, 7)));

    [Fact]
    public void ALowBatteryAtTheStartIsNoNewsButTheNextMarkIs() => Assert.Equal([10], Warnings(new PowerNotices(), (false, 15), (false, 14), (false, 10)));

    [Fact]
    public void ChargingBelowAMarkNeverWarns() => Assert.Empty(Warnings(new PowerNotices(), (true, 22), (true, 20), (true, 9)));

    [Fact]
    public void AWarningThatCouldNotBeShownComesWithTheNextReading()
    {
        var rules = new PowerNotices();
        Assert.Equal([20], Warnings(rules, (false, 30), (false, 20)));
        rules.WarnAgain();
        Assert.Equal([19, 10], Warnings(rules, (false, 19), (false, 18), (false, 10)));
        rules.WarnAgain();
        Assert.Equal([9], Warnings(rules, (false, 9), (false, 8)));
    }

    [Fact]
    public void TheChargerGivesANoticeEachTimeItIsConnected()
    {
        var rules = new PowerNotices();
        Assert.Null(rules.Next(new(true, 50))); // it was there already
        Assert.Null(rules.Next(new(true, 51)));
        Assert.Null(rules.Next(new(false, 51)));
        Assert.Equal(new Notice(NoticeKind.ChargerConnected, 51), rules.Next(new(true, 51)));
        Assert.Null(rules.Next(new(true, 52)));
    }

    [Fact]
    public void ADeviceIsSilentForHalfAMinuteAfterEachConnection()
    {
        var clock = new Clock();
        var rules = new BluetoothNotices(clock);
        Assert.Equal("Buds", rules.Connected(" Buds\r\n")?.Name);
        clock.Now += TimeSpan.FromSeconds(20);
        Assert.Null(rules.Connected("Buds"));
        Assert.NotNull(rules.Connected("Speaker"));
        clock.Now += TimeSpan.FromSeconds(20);
        Assert.Null(rules.Connected("Buds")); // still coming and going
        clock.Now += BluetoothNotices.Quiet;
        Assert.NotNull(rules.Connected("Buds"));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData(" \u0007\t")]
    public void ADeviceWithoutANameStillGivesANotice(string? name)
    {
        var notice = new BluetoothNotices(new Clock()).Connected(name);
        Assert.Equal(NoticeKind.BluetoothConnected, notice?.Kind);
        Assert.Null(notice?.Name);
    }

    [Fact]
    public void ALongNameIsCutAndANoticeNeverPrintsIt()
    {
        var notice = new BluetoothNotices(new Clock()).Connected(new string('x', 500))!;
        Assert.Equal(60, notice.Name!.Length);
        Assert.Equal("BluetoothConnected", $"{notice}");
    }

    [Fact]
    public void NothingListensWhileNoticesAreOffAndNothingIsRemembered()
    {
        var power = new Power();
        var bluetooth = new Bluetooth();
        var notices = new List<Notice>();
        using var monitor = new NoticeMonitor(power, bluetooth, new Clock());
        monitor.Raised += notices.Add;
        monitor.SetEnabled(false);
        Assert.Equal((0, 0), (power.Starts, power.Stops));
        bluetooth.Say("Buds"); // a late event
        Assert.Empty(notices);

        monitor.SetEnabled(true);
        monitor.SetEnabled(true);
        Assert.Equal(1, power.Starts);
        power.Say(false, 50);
        power.Say(false, 20);
        bluetooth.Say("Buds");
        Assert.Equal([NoticeKind.BatteryLow, NoticeKind.BluetoothConnected], notices.Select(n => n.Kind));
        monitor.NotShown(notices[1]); // over
        monitor.NotShown(notices[0]); // comes again
        power.Say(false, 19);
        Assert.Equal(19, notices[^1].Percent);

        monitor.SetEnabled(false);
        Assert.False(power.Listening || bluetooth.Listening);
        power.Say(true, 20);
        monitor.SetEnabled(true);
        power.Say(true, 21); // the first reading after a start says nothing
        bluetooth.Say("Buds");
        Assert.Equal(4, notices.Count);
    }

    [Fact]
    public void ASourceThatDoesNotWorkIsLeftOutAndLoggedWithoutDetails()
    {
        var log = new Log();
        var bluetooth = new Bluetooth();
        var notices = new List<Notice>();
        var monitor = new NoticeMonitor(new Power(works: false), bluetooth, new Clock(), log);
        monitor.Raised += notices.Add;
        monitor.SetEnabled(true);
        bluetooth.Say("Buds of a person");

        Assert.Single(notices);
        var entry = Assert.Single(log.Events);
        Assert.Equal(("notices.power.failed", ErrorCode.IoFailure), (entry.EventId, entry.Error));

        monitor.Dispose();
        monitor.Dispose();
        monitor.SetEnabled(true);
        Assert.False(bluetooth.Listening);
        bluetooth.Say("Speaker");
        Assert.Single(notices);
    }
}
