using Lunar.Application.Abstractions.Diagnostics;
using Lunar.Application.Abstractions.Settings;
using Lunar.Application.Abstractions.Shell;
using Lunar.Application.Abstractions.System;
using Lunar.Application.Tests.Fakes;
using Lunar.Desktop.Composition;
using Lunar.Desktop.Shell;
using Lunar.Infrastructure.Logging;
using Lunar.Infrastructure.Settings;
using Lunar.Infrastructure.Startup;
using Lunar.Windows.Environment;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace Lunar.Desktop.UITests.Composition;

// Container behavior only (no WPF/UI is created); name follows the canonical UI test project.
public sealed class ServiceRegistrationTests
{
    [Fact]
    public void EmptyCompositionBuilds()
    {
        using var provider = ServiceRegistration.BuildServiceProvider();

        Assert.NotNull(provider);
    }

    [Fact]
    public void InstanceCoordinatorIsRegisteredAsOneSingletonAndOverridable()
    {
        // The log is replaced so this test never creates files in the real %LocalAppData%\Lunar\Logs.
        using var provider = ServiceRegistration.BuildServiceProvider(
            services => services.AddSingleton<IDiagnosticLog>(new NullLog()));

        var first = provider.GetRequiredService<IInstanceCoordinator>();

        Assert.Same(first, provider.GetRequiredService<IInstanceCoordinator>());
        Assert.IsType<SingleInstanceCoordinator>(first);

        using var overridden = ServiceRegistration.BuildServiceProvider(
            services => services.AddSingleton<IInstanceCoordinator>(_ => new SingleInstanceCoordinator("Lunar.Tests.Override")));
        Assert.NotSame(first, overridden.GetRequiredService<IInstanceCoordinator>());
    }

    [Fact]
    public void TheIslandHasAContainerOfItsOwnThatLeavesTheRestAlone() // FE-79
    {
        using var shared = ServiceRegistration.BuildServiceProvider(
            services => services.AddSingleton<IDiagnosticLog>(new NullLog()));
        var displays = shared.GetRequiredService<IWindowEnvironment>();
        var settings = shared.GetRequiredService<Lunar.Application.Settings.SettingsService>();

        Lunar.Application.Notes.NotesService notes;
        using (var island = ServiceRegistration.BuildIslandServices(shared))
        {
            Assert.Same(displays, island.GetRequiredService<IWindowEnvironment>());
            Assert.Same(settings, island.GetRequiredService<Lunar.Application.Settings.SettingsService>());
            Assert.Same(shared.GetRequiredService<IDiagnosticLog>(), island.GetRequiredService<IDiagnosticLog>());
            notes = island.GetRequiredService<Lunar.Application.Notes.NotesService>();
            Assert.Same(notes, island.GetRequiredService<Lunar.Application.Notes.NotesService>());
        }

        // Closing the island's container closed nothing that the rest still uses, and the next island starts anew.
        displays.DisplaysChanged += Nothing;
        Assert.True(displays.Start().IsSuccess);
        displays.DisplaysChanged -= Nothing;
        using var next = ServiceRegistration.BuildIslandServices(shared);
        Assert.NotSame(notes, next.GetRequiredService<Lunar.Application.Notes.NotesService>());

        static void Nothing()
        {
        }
    }

    [Fact]
    public void IslandViewModelIsTransientSoEachWindowGetsItsOwn()
    {
        using var provider = ServiceRegistration.BuildServiceProvider(
            services => services.AddSingleton<IDiagnosticLog>(new NullLog()));

        var first = provider.GetRequiredService<IslandViewModel>();
        var second = provider.GetRequiredService<IslandViewModel>();

        Assert.NotSame(first, second);
    }

    [Fact]
    public void SettingsRepositoryIsRegisteredAsSingletonWithoutTouchingDisk()
    {
        using var provider = ServiceRegistration.BuildServiceProvider(
            services => services.AddSingleton<IDiagnosticLog>(new NullLog()));

        var repository = provider.GetRequiredService<ISettingsRepository>();

        Assert.Same(repository, provider.GetRequiredService<ISettingsRepository>());
        Assert.IsType<JsonSettingsRepository>(repository); // constructing reads and writes nothing
    }

    [Fact]
    public void DisplayEnvironmentAndSettingsLauncherAreRegisteredAsSingletons()
    {
        using var provider = ServiceRegistration.BuildServiceProvider(
            services => services.AddSingleton<IDiagnosticLog>(new NullLog()));

        var environment = provider.GetRequiredService<IWindowEnvironment>();
        var launcher = provider.GetRequiredService<ISystemSettingsLauncher>();

        Assert.Same(environment, provider.GetRequiredService<IWindowEnvironment>());
        Assert.Same(launcher, provider.GetRequiredService<ISystemSettingsLauncher>());
        Assert.IsType<Lunar.Application.Shell.SharedWindowEnvironment>(environment);
        Assert.IsType<WindowsSettingsLauncher>(launcher);
        Assert.True(environment.GetDisplays().IsSuccess); // resolving does not start the listener; reading works
    }

    [Fact]
    public void StartWithWindowsIsOneRegistrationForTheRunningExecutable()
    {
        using var provider = ServiceRegistration.BuildServiceProvider(
            services => services.AddSingleton<IDiagnosticLog>(new NullLog()));

        var startup = provider.GetRequiredService<Lunar.Application.Abstractions.System.IStartupRegistration>();

        Assert.Same(startup, provider.GetRequiredService<Lunar.Application.Abstractions.System.IStartupRegistration>());
        Assert.IsType<Lunar.Infrastructure.Startup.StartupRegistrationService>(startup);
        // Resolving it registers nothing: the user's Run list is only written when the switch is turned on (not done here).
    }

    [Fact]
    public async Task VolumeServiceIsOneSingletonAndTheContainerCanDisposeIt()
    {
        var provider = ServiceRegistration.BuildServiceProvider(
            services => services.AddSingleton<IDiagnosticLog>(new NullLog()));

        var volume = provider.GetRequiredService<IVolumeService>();

        Assert.Same(volume, provider.GetRequiredService<IVolumeService>());
        Assert.IsType<Lunar.Windows.Audio.CoreAudioVolumeService>(volume);
        provider.Dispose(); // synchronous disposal at shutdown must not throw for a service that is also IAsyncDisposable
        Assert.Equal(Lunar.Domain.Shared.ErrorCode.DeviceUnavailable, (await volume.GetAsync(CancellationToken.None)).Error?.Code);
    }

    [Fact]
    public void OneWindowsClockServesBothClockPorts()
    {
        using var provider = ServiceRegistration.BuildServiceProvider(
            services => services.AddSingleton<IDiagnosticLog>(new NullLog()));

        var clock = provider.GetRequiredService<IClock>();
        var localeClock = provider.GetRequiredService<ILocaleClock>();

        Assert.Same(clock, localeClock);
        Assert.Same(clock, provider.GetRequiredService<IClock>());
        Assert.IsType<WindowsClock>(clock);
        Assert.NotNull(localeClock.Culture);
        Assert.NotNull(localeClock.TimeZone);
    }

    [Fact]
    public void DiagnosticLogIsOneSharedSingletonBackedBySerilog()
    {
        var directory = Path.Combine(Path.GetTempPath(), "Lunar.Tests." + Guid.NewGuid().ToString("N"));
        try
        {
            using var provider = ServiceRegistration.BuildServiceProvider(services =>
                services.AddSingleton<SerilogDiagnosticLog>(_ => new SerilogDiagnosticLog(directory, diagnosticsEnabled: false)));

            var log = provider.GetRequiredService<IDiagnosticLog>();

            Assert.Same(log, provider.GetRequiredService<IDiagnosticLog>());
            Assert.Same(log, provider.GetRequiredService<SerilogDiagnosticLog>());
        }
        finally
        {
            if (Directory.Exists(directory))
                Directory.Delete(directory, recursive: true);
        }
    }

    private sealed class NullLog : IDiagnosticLog
    {
        public void Write(DiagnosticEvent diagnosticEvent)
        {
        }
    }

    [Fact]
    public async Task PortResolvesToOneSingletonAndIsDisposedWithTheProvider()
    {
        var provider = ServiceRegistration.BuildServiceProvider(
            services => services.AddSingleton<IVolumeService>(_ => new FakeVolumeService()));

        var first = provider.GetRequiredService<IVolumeService>();
        var second = provider.GetRequiredService<IVolumeService>();
        Assert.Same(first, second);

        await provider.DisposeAsync();

        Assert.True(((FakeVolumeService)first).IsDisposed);
    }

    [Fact]
    public async Task ScopedServiceIsDisposedWithItsScopeOnly()
    {
        await using var provider = ServiceRegistration.BuildServiceProvider(
            services => services.AddScoped<IVolumeService>(_ => new FakeVolumeService()));

        IVolumeService inScope;
        await using (var scope = provider.CreateAsyncScope())
        {
            inScope = scope.ServiceProvider.GetRequiredService<IVolumeService>();
            Assert.Same(inScope, scope.ServiceProvider.GetRequiredService<IVolumeService>());
            Assert.False(((FakeVolumeService)inScope).IsDisposed);
        }

        Assert.True(((FakeVolumeService)inScope).IsDisposed);
        await using var other = provider.CreateAsyncScope();
        Assert.NotSame(inScope, other.ServiceProvider.GetRequiredService<IVolumeService>());
    }

    [Fact]
    public void ScopedServiceCannotBeResolvedFromTheRoot()
    {
        using var provider = ServiceRegistration.BuildServiceProvider(
            services => services.AddScoped<IVolumeService>(_ => new FakeVolumeService()));

        Assert.Throws<InvalidOperationException>(() => provider.GetRequiredService<IVolumeService>());
    }

    [Fact]
    public void SingletonDependingOnScopedServiceFailsAtBuild()
    {
        Assert.ThrowsAny<Exception>(() => ServiceRegistration.BuildServiceProvider(services =>
        {
            services.AddScoped<IVolumeService>(_ => new FakeVolumeService());
            services.AddSingleton<VolumeConsumer>();
        }));
    }

    [Fact]
    public void MissingRegistrationFailsAtBuildNotAtFirstUse()
    {
        Assert.ThrowsAny<Exception>(() => ServiceRegistration.BuildServiceProvider(
            services => services.AddSingleton<MissingConsumer>())); // nothing registers IMissingPort
    }

    [Fact]
    public async Task WifiServiceIsOneSingletonAndTheContainerCanDisposeIt()
    {
        var provider = ServiceRegistration.BuildServiceProvider(
            services => services.AddSingleton<IDiagnosticLog>(new NullLog()));

        var wifi = provider.GetRequiredService<IWifiService>();

        Assert.Same(wifi, provider.GetRequiredService<IWifiService>());
        Assert.IsType<Lunar.Windows.Network.NativeWifiService>(wifi);
        provider.Dispose(); // synchronous disposal at shutdown must not throw for a service that is also IAsyncDisposable
        Assert.Equal(Lunar.Domain.Shared.ErrorCode.DeviceUnavailable, (await wifi.GetAsync(CancellationToken.None)).Error?.Code);
    }

    [Fact]
    public async Task BluetoothServiceIsOneSingletonAndTheContainerCanDisposeIt()
    {
        var provider = ServiceRegistration.BuildServiceProvider(
            services => services.AddSingleton<IDiagnosticLog>(new NullLog()));

        var bluetooth = provider.GetRequiredService<IBluetoothService>();

        Assert.Same(bluetooth, provider.GetRequiredService<IBluetoothService>());
        Assert.IsType<Lunar.Windows.Bluetooth.WindowsBluetoothService>(bluetooth);
        provider.Dispose();
        Assert.Equal(Lunar.Domain.Shared.ErrorCode.DeviceUnavailable, (await bluetooth.GetAsync(CancellationToken.None)).Error?.Code);
    }

    private interface IMissingPort;

    private sealed class MissingConsumer(IMissingPort port)
    {
        public IMissingPort Port { get; } = port;
    }

    [Fact]
    public async Task MediaServicesAreSingletonsAndTheContainerDisposesThemInOrder()
    {
        var provider = ServiceRegistration.BuildServiceProvider(
            services => services.AddSingleton<IDiagnosticLog>(new NullLog()));

        var media = provider.GetRequiredService<Lunar.Application.Abstractions.Media.IMediaService>();
        var tracker = provider.GetRequiredService<Lunar.Application.Media.UseCases.MediaSessionTracker>();

        Assert.Same(media, provider.GetRequiredService<Lunar.Application.Abstractions.Media.IMediaService>());
        Assert.Same(tracker, provider.GetRequiredService<Lunar.Application.Media.UseCases.MediaSessionTracker>());
        Assert.Same(provider.GetRequiredService<Lunar.Application.Media.UseCases.MediaTransport>(), provider.GetRequiredService<Lunar.Application.Media.UseCases.MediaTransport>());
        Assert.Same(provider.GetRequiredService<Lunar.Application.Media.UseCases.SeekMedia>(), provider.GetRequiredService<Lunar.Application.Media.UseCases.SeekMedia>());
        Assert.IsType<Lunar.Windows.Media.GsmtcMediaService>(media);

        provider.Dispose(); // the tracker stops listening before the service closes

        Assert.Equal(Lunar.Domain.Shared.ErrorCode.DeviceUnavailable, (await media.GetSessionsAsync(CancellationToken.None)).Error?.Code);
        Assert.Equal(Lunar.Domain.Shared.ErrorCode.DeviceUnavailable, tracker.Select("a").Error?.Code);
    }

    private sealed class VolumeConsumer(IVolumeService volume)
    {
        public IVolumeService Volume { get; } = volume;
    }
}
