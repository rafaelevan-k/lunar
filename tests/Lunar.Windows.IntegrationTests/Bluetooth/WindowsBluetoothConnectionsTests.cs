using System.Diagnostics;
using Lunar.Application.Abstractions.Diagnostics;
using Lunar.Domain.Shared;
using Lunar.Windows.Bluetooth;
using Xunit;

namespace Lunar.Windows.IntegrationTests.Bluetooth;

// BE-60: connected devices through a replaced watcher, and the real watcher once. No device name is ever written to the output.
public sealed class WindowsBluetoothConnectionsTests
{
    private sealed class Watcher(Exception? failure = null) : IBluetoothWatcher
    {
        public Action<string?>? Connected { get; private set; }

        public bool Disposed { get; private set; }

        public void Start(Action<string?> connected)
        {
            if (failure is not null)
                throw failure;
            Connected = connected;
        }

        public void Dispose() => Disposed = true;
    }

    private sealed class Log : IDiagnosticLog
    {
        public List<DiagnosticEvent> Events { get; } = [];

        public void Write(DiagnosticEvent diagnosticEvent) => Events.Add(diagnosticEvent);
    }

    [Fact]
    public void EachStartHasItsOwnWatcherAndAStopReleasesIt()
    {
        var made = new List<Watcher>();
        using var source = new WindowsBluetoothConnections(() =>
        {
            made.Add(new Watcher());
            return made[^1];
        });
        var names = new List<string?>();
        source.Connected += names.Add;
        Assert.Empty(made);
        Assert.True(source.Start().IsSuccess);
        Assert.True(source.Start().IsSuccess);
        made.Single().Connected!("Buds");
        made.Single().Connected!(null);
        Assert.Equal(["Buds", null], names);

        source.Stop();
        source.Stop();
        Assert.True(made[0].Disposed);
        Assert.True(source.Start().IsSuccess);
        Assert.Equal(2, made.Count);
        source.Dispose();
        Assert.True(made[1].Disposed);
        Assert.Equal(ErrorCode.InvalidInput, source.Start().Error!.Code);
    }

    [Theory]
    [InlineData(true, ErrorCode.Unsupported)]
    [InlineData(false, ErrorCode.IoFailure)]
    public void AWindowsWithoutItOrARefusalIsAnOrdinaryFailure(bool missing, ErrorCode expected)
    {
        var log = new Log();
        var watcher = new Watcher(missing ? new PlatformNotSupportedException() : new UnauthorizedAccessException());
        using var source = new WindowsBluetoothConnections(() => watcher, log);
        Assert.Equal(expected, source.Start().Error!.Code);
        Assert.True(watcher.Disposed);
        Assert.Equal("bluetooth.connections.failed", Assert.Single(log.Events).EventId);
    }

    [Fact]
    public void AHandlerThatThrowsIsLoggedWithoutTheName()
    {
        var log = new Log();
        var watcher = new Watcher();
        using var source = new WindowsBluetoothConnections(() => watcher, log);
        source.Connected += name => throw new InvalidOperationException(name);
        source.Start();
        watcher.Connected!("A person's headphones");
        Assert.DoesNotContain("person", Assert.Single(log.Events).ToString(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task TheRealWatcherListsWithoutReportingWhatIsConnectedAlready()
    {
        using var watcher = new WinRtBluetoothWatcher();
        try
        {
            watcher.Start(_ => Assert.Fail("Only devices that connect later are reported."));
        }
        catch (Exception ex) when (ex is not Xunit.Sdk.XunitException)
        {
            Assert.Skip("This PC has no Bluetooth watcher: " + ex.GetType().Name);
        }

        var clock = Stopwatch.StartNew();
        while (!watcher.Listed && clock.Elapsed < TimeSpan.FromSeconds(20))
            await Task.Delay(50, TestContext.Current.CancellationToken);
        TestContext.Current.SendDiagnosticMessage($"Listed: {watcher.Listed} after {clock.ElapsedMilliseconds} ms");
        if (!watcher.Listed)
            Assert.Skip("Windows did not finish its list here; no Bluetooth service.");
    }
}
