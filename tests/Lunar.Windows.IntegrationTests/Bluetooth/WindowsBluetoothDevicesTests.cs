using Lunar.Application.Abstractions.Diagnostics;
using Lunar.Application.System.Models;
using Lunar.Domain.Shared;
using Lunar.Windows.Bluetooth;
using Xunit;

namespace Lunar.Windows.IntegrationTests.Bluetooth;

// BE-84: what is connected, through a replaced backend, and the real one once. No device name is ever written to the output.
public sealed class WindowsBluetoothDevicesTests
{
    private static readonly Guid Buds = Guid.NewGuid();
    private static readonly Guid Mouse = Guid.NewGuid();

    private sealed class Backend : IDeviceBackend
    {
        private Action? _changed;

        public IReadOnlyList<FoundDevice> Connected { get; private set; } = [];

        public Dictionary<Guid, int> Batteries { get; set; } = [];

        public Exception? Failure { get; init; }

        public Exception? ReadFailure { get; set; }

        public int Reads { get; private set; }

        public bool Disposed { get; private set; }

        public void Start(Action changed) => _changed = Failure is null ? changed : throw Failure;

        public void Tell(params FoundDevice[] connected)
        {
            Connected = connected;
            _changed?.Invoke();
        }

        public Task<IReadOnlyDictionary<Guid, int>> ReadBatteriesAsync(CancellationToken ct)
        {
            Reads++;
            return ReadFailure is not null ? Task.FromException<IReadOnlyDictionary<Guid, int>>(ReadFailure) : Task.FromResult<IReadOnlyDictionary<Guid, int>>(new Dictionary<Guid, int>(Batteries));
        }

        public void Dispose() => Disposed = true;
    }

    private sealed class Time : TimeProvider
    {
        private TimerCallback? _callback;

        public TimeSpan? Due { get; private set; }

        public void Fire()
        {
            Due = null;
            _callback!(null);
        }

        public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period)
        {
            _callback = callback;
            return new Tick(this);
        }

        private sealed class Tick(Time time) : ITimer
        {
            public bool Change(TimeSpan dueTime, TimeSpan period)
            {
                time.Due = dueTime;
                return true;
            }

            public void Dispose() => time.Due = null;

            public ValueTask DisposeAsync()
            {
                Dispose();
                return ValueTask.CompletedTask;
            }
        }
    }

    private sealed class Log : IDiagnosticLog
    {
        public List<DiagnosticEvent> Events { get; } = [];

        public void Write(DiagnosticEvent diagnosticEvent) => Events.Add(diagnosticEvent);
    }

    private static FoundDevice Device(string key, Guid container, string? name, int major = 0, int minor = 0, int appearance = 0) => new(key, container, name, major, minor, appearance);

    [Fact]
    public void ConnectedDevicesAreToldSoundFirstWithABatteryOnlyWhenThereIsOne()
    {
        var (backend, time) = (new Backend(), new Time());
        using var devices = new WindowsBluetoothDevices(() => backend, time);
        List<IReadOnlyList<ConnectedDevice>> told = [];
        devices.Changed += told.Add;
        Assert.True(devices.Start().IsSuccess);
        Assert.Null(time.Due); // nothing is connected: nothing runs

        backend.Tell(Device("m", Mouse, "A mouse", appearance: 962), Device("b", Buds, "Buds", 4, 1));
        Assert.Equal([new ConnectedDevice("Buds", DeviceKind.Headphones, null), new ConnectedDevice("A mouse", DeviceKind.Mouse, null)], told[^1]);

        time.Fire(); // Windows does not know it yet
        Assert.Single(told);
        backend.Batteries[Buds] = 70;
        Assert.Equal(WindowsBluetoothDevices.AfterAChange[1], time.Due);
        time.Fire();
        Assert.Equal([70, null], told[^1].Select(d => d.BatteryPercent));
        time.Fire();
        Assert.Equal(WindowsBluetoothDevices.Later, time.Due);
        backend.Batteries[Buds] = 0;
        time.Fire();
        Assert.Equal(0, told[^1][0].BatteryPercent);
        Assert.Equal(3, told.Count);

        backend.Tell();
        Assert.Empty(told[^1]);
        time.Fire(); // the one that was still to come
        Assert.Null(time.Due);
    }

    [Fact]
    public void TheTwoPartsOfOneDeviceAreOneDevice()
    {
        var (backend, time) = (new Backend { Batteries = { [Buds] = 40 } }, new Time());
        using var devices = new WindowsBluetoothDevices(() => backend, time);
        IReadOnlyList<ConnectedDevice> last = [];
        devices.Changed += now => last = now;
        devices.Start();
        backend.Tell(Device("le", Buds, null), Device("classic", Buds, "Buds", 4, 6), Device("x", Guid.Empty, "One"), Device("y", Guid.Empty, "Two"));
        time.Fire();
        Assert.Equal([new("Buds", DeviceKind.Headphones, 40), new("One", DeviceKind.Other, null), new ConnectedDevice("Two", DeviceKind.Other, null)], last);
    }

    [Fact]
    public void AStopReleasesEverythingAndItCanBeginAgain()
    {
        List<Backend> made = [];
        var time = new Time();
        using var devices = new WindowsBluetoothDevices(() =>
        {
            made.Add(new Backend());
            return made[^1];
        }, time);
        var told = 0;
        devices.Changed += _ => told++;
        Assert.Empty(made);
        devices.Start();
        devices.Start();
        made.Single().Tell(Device("b", Buds, "Buds", 4, 1));
        devices.Stop();
        Assert.True(made[0].Disposed);
        Assert.Null(time.Due);
        made[0].Tell();
        Assert.Equal(1, told);
        devices.Start();
        made[1].Tell(Device("b", Buds, "Buds", 4, 1)); // told again: who asks begins with nothing
        Assert.Equal(2, told);
        devices.Dispose();
        Assert.True(made[1].Disposed);
        Assert.Equal(ErrorCode.InvalidInput, devices.Start().Error!.Code);
    }

    [Fact]
    public void AFailureIsLoggedWithoutAnythingAboutADevice()
    {
        var log = new Log();
        using (var refused = new WindowsBluetoothDevices(() => new Backend { Failure = new UnauthorizedAccessException("Buds") }, new Time(), log))
            Assert.Equal(ErrorCode.IoFailure, refused.Start().Error!.Code);
        using (var missing = new WindowsBluetoothDevices(() => throw new PlatformNotSupportedException(), new Time(), log))
            Assert.Equal(ErrorCode.Unsupported, missing.Start().Error!.Code);

        var (backend, time) = (new Backend { ReadFailure = new IOException("Buds") }, new Time());
        using var devices = new WindowsBluetoothDevices(() => backend, time, log);
        devices.Changed += _ => throw new InvalidOperationException("Buds");
        devices.Start();
        backend.Tell(Device("b", Buds, "Buds", 4, 1));
        time.Fire();
        Assert.NotNull(time.Due); // it goes on
        Assert.Equal(4, log.Events.Count);
        Assert.All(log.Events, e => Assert.DoesNotContain("Buds", e.ToString(), StringComparison.Ordinal));
        Assert.DoesNotContain("Buds", new ConnectedDevice("Buds", DeviceKind.Headphones, 5).ToString(), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(4, 1, 0, DeviceKind.Headphones)]
    [InlineData(4, 6, 0, DeviceKind.Headphones)]
    [InlineData(4, 5, 0, DeviceKind.Speaker)]
    [InlineData(2, 3, 0, DeviceKind.Phone)]
    [InlineData(1, 3, 0, DeviceKind.Computer)]
    [InlineData(5, 0x10, 0, DeviceKind.Keyboard)]
    [InlineData(5, 0x20, 0, DeviceKind.Mouse)]
    [InlineData(5, 2, 0, DeviceKind.Controller)]
    [InlineData(7, 1, 0, DeviceKind.Watch)]
    [InlineData(0, 0, 961, DeviceKind.Keyboard)]
    [InlineData(0, 0, 964, DeviceKind.Controller)]
    [InlineData(0, 0, 0x0941, DeviceKind.Headphones)]
    [InlineData(0, 0, 0x0841, DeviceKind.Speaker)]
    [InlineData(0, 0, 192, DeviceKind.Watch)]
    [InlineData(0, 0, 0, DeviceKind.Other)]
    public void TheKindComesFromTheNumbersOfTheStandard(int major, int minor, int appearance, DeviceKind kind) =>
        Assert.Equal(kind, DeviceKinds.Of(Device("k", Guid.Empty, null, major, minor, appearance)));

    [Fact]
    public async Task TheRealOneStartsReadsAndStops()
    {
        using var backend = new WinRtDeviceBackend();
        var changes = 0;
        backend.Start(() => Interlocked.Increment(ref changes));
        var batteries = await backend.ReadBatteriesAsync(TestContext.Current.CancellationToken);
        Assert.All(batteries.Values, percent => Assert.InRange(percent, 0, 100));
        await Task.Delay(1500, TestContext.Current.CancellationToken);
        TestContext.Current.TestOutputHelper!.WriteLine($"{backend.Connected.Count} connected: {string.Join(", ", backend.Connected.Select(DeviceKinds.Of))}; {batteries.Count} batteries known; {changes} changes");
    }
}
