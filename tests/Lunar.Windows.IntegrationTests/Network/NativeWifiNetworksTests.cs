using Lunar.Application.Abstractions.Diagnostics;
using Lunar.Application.System.Models;
using Lunar.Domain.Shared;
using Lunar.Windows.Network;
using Xunit;

namespace Lunar.Windows.IntegrationTests.Network;

// BE-85: the networks in reach, through a replaced backend, and the real list once. No network name is ever written to the output.
public sealed class NativeWifiNetworksTests
{
    private static readonly Guid Adapter = Guid.NewGuid();

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private sealed class Backend : IWlanNetworkBackend
    {
        public List<WlanNetwork>? Found { get; set; } = [];

        public WlanException? Failure { get; set; }

        public int Scans { get; private set; }

        public List<string> Joined { get; } = [];

        public IReadOnlyList<WlanNetwork>? Read() => Failure is null ? Found : throw Failure;

        public void Scan() => Scans++;

        public void Join(WlanNetwork network) => Joined.Add(network.Profile);
    }

    private sealed class Log : IDiagnosticLog
    {
        public List<DiagnosticEvent> Events { get; } = [];

        public void Write(DiagnosticEvent diagnosticEvent) => Events.Add(diagnosticEvent);
    }

    private static WlanNetwork Net(string name, int signal, string profile = "", bool secured = true, bool connected = false) => new(Adapter, name, profile, signal, secured, connected);

    private static NativeWifiNetworks Over(Backend backend, Action? step = null, Log? log = null) => new(backend, (_, _) =>
    {
        step?.Invoke();
        return Task.CompletedTask;
    }, log);

    [Fact]
    public async Task EachNetworkIsThereOnceTheConnectedOneFirst()
    {
        var backend = new Backend { Found = [Net("Cafe", 90, secured: false), Net("Home", 60, "Home", connected: true), Net("Home", 64), Net("", 99), Net("Far", 10), Net("Bad\u0001", 50)] };
        var read = await Over(backend).ReadAsync(Ct);
        Assert.Equal([new("Home", 64, true, true, true), new("Cafe", 90, false, false, false), new WifiNetwork("Far", 10, true, false, false)], read.Value);
        Assert.DoesNotContain("Home", read.Value[0].ToString(), StringComparison.Ordinal);
        Assert.Equal(0, backend.Scans); // only when asked
        Assert.True((await Over(backend).ScanAsync(Ct)).IsSuccess);
        Assert.Equal(1, backend.Scans);
    }

    [Fact]
    public async Task DeniedOffAndNoAdapterAreToldApart()
    {
        var log = new Log();
        var backend = new Backend { Found = null };
        var networks = Over(backend, log: log);
        Assert.Equal(ErrorCode.Unsupported, (await networks.ReadAsync(Ct)).Error!.Code);
        foreach (var (failure, expected) in new[]
        {
            (new WlanException(WlanFailure.AccessDenied, 5, "x"), ErrorCode.AccessDenied),
            (new WlanException(WlanFailure.Other, unchecked((int)0x80342002), "x"), ErrorCode.DeviceUnavailable),
            (new WlanException(WlanFailure.ServiceUnavailable, 1062, "x"), ErrorCode.DeviceUnavailable),
            (new WlanException(WlanFailure.NotSupported, 50, "x"), ErrorCode.Unsupported)
        })
        {
            backend.Failure = failure;
            Assert.Equal(expected, (await networks.ReadAsync(Ct)).Error!.Code);
        }

        Assert.Empty(log.Events); // these are states, not faults
        backend.Failure = new WlanException(WlanFailure.Other, 87, "x");
        Assert.Equal(ErrorCode.IoFailure, (await networks.ReadAsync(Ct)).Error!.Code);
        Assert.Equal("wifi.networks.failed", Assert.Single(log.Events).EventId);
        Assert.True((await networks.ReadAsync(new CancellationToken(true))).IsCancelled);
    }

    [Fact]
    public async Task AKnownNetworkIsJoinedAndOnlyAConnectionIsASuccess()
    {
        var backend = new Backend { Found = [Net("Home", 40, "Home 2"), Net("New", 80)] };
        var steps = 0;
        var networks = Over(backend, () =>
        {
            if (++steps == 3)
                backend.Found = [Net("Home", 40, "Home 2", connected: true)];
        });
        Assert.True((await networks.JoinAsync("Home", Ct)).IsSuccess);
        Assert.Equal((3, "Home 2"), (steps, Assert.Single(backend.Joined)));
        Assert.True((await networks.JoinAsync("Home", Ct)).IsSuccess); // it is there already
        Assert.Single(backend.Joined);
    }

    [Fact]
    public async Task ANewNetworkAndOneThatDoesNotConnectFail()
    {
        var backend = new Backend { Found = [Net("Home", 40, "Home"), Net("New", 80)] };
        Assert.Equal(ErrorCode.InvalidInput, (await Over(backend).JoinAsync("New", Ct)).Error!.Code);
        Assert.Empty(backend.Joined);
        Assert.Equal(ErrorCode.Timeout, (await Over(backend).JoinAsync("Home", Ct)).Error!.Code);
        using var stop = new CancellationTokenSource();
        Assert.True((await Over(backend, stop.Cancel).JoinAsync("Home", stop.Token)).IsCancelled);
    }

    [Fact]
    public async Task TheRealListIsReadOrRefusedInAKnownWay()
    {
        var read = await new NativeWifiNetworks().ReadAsync(Ct);
        if (read.IsSuccess)
        {
            Assert.All(read.Value, network => Assert.InRange(network.Signal, 0, 100));
            TestContext.Current.TestOutputHelper!.WriteLine($"{read.Value.Count} networks, {read.Value.Count(n => n.IsKnown)} known, {read.Value.Count(n => n.IsConnected)} connected, {read.Value.Count(n => n.IsSecured)} secured");
        }
        else
        {
            Assert.NotEqual(ErrorCode.Unexpected, read.Error!.Code);
            TestContext.Current.TestOutputHelper!.WriteLine($"refused: {read.Error.Code}");
        }
    }
}
