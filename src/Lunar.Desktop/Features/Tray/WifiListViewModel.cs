using System.ComponentModel;
using System.Windows.Input;
using Lunar.Application.Abstractions.System;
using Lunar.Application.System.Models;
using Lunar.Desktop.Resources;
using Lunar.Desktop.Shell;
using Lunar.Domain.Shared;

namespace Lunar.Desktop.Features.Tray;

/// <summary>
/// The networks in the Wi-Fi panel (ADR-0050, FE-85). They are read only while the panel is open and forgotten when it closes. One that Windows has saved is
/// joined with a click; for any other Windows opens its own list, so no password is ever typed into Lunar. UI thread only.
/// </summary>
internal sealed class WifiListViewModel : INotifyPropertyChanged, IDisposable
{
    private const int Most = 6;

    // After the first reading Windows is asked to look around; what it finds comes in over some seconds.
    private static readonly TimeSpan[] Steps = [TimeSpan.FromSeconds(1.5), TimeSpan.FromSeconds(2), TimeSpan.FromSeconds(3)];
    private static readonly TimeSpan Later = TimeSpan.FromSeconds(10);

    private readonly IWifiNetworks _networks;
    private readonly Action<SettingsPage> _openWindows;
    private readonly Func<TimeSpan, CancellationToken, Task> _wait;
    private readonly CancellationTokenSource _lifetime = new();
    private CancellationTokenSource? _open;
    private IReadOnlyList<WifiNetwork> _found = [];
    private string? _joining;
    private bool _disposed;

    /// <param name="openWindows">Opens a page or a list of Windows.</param>
    public WifiListViewModel(IWifiNetworks networks, Action<SettingsPage> openWindows, Func<TimeSpan, CancellationToken, Task>? wait = null)
    {
        ArgumentNullException.ThrowIfNull(networks);
        ArgumentNullException.ThrowIfNull(openWindows);
        _networks = networks;
        _openWindows = openWindows;
        _wait = wait ?? Task.Delay;
        OtherCommand = new RelayCommand(() => _openWindows(SettingsPage.AvailableNetworks));
        AllowCommand = new RelayCommand(() => _openWindows(SettingsPage.Location));
    }

    public event PropertyChangedEventHandler? PropertyChanged;

    public IReadOnlyList<WifiRow> Rows { get; private set; } = [];

    /// <summary>Why there is no list, or that there is none yet.</summary>
    public string? Note { get; private set; }

    /// <summary>Windows does not let Lunar see networks.</summary>
    public bool IsDenied { get; private set; }

    /// <summary>The last network that was chosen did not connect.</summary>
    public string? Problem { get; private set; }

    public ICommand OtherCommand { get; }

    public ICommand AllowCommand { get; }

    /// <summary>The reading or joining that runs now; for tests.</summary>
    internal Task Settled { get; private set; } = Task.CompletedTask;

    /// <summary>The panel is open.</summary>
    internal void Open()
    {
        if (_disposed || _open is not null)
            return;
        _open = CancellationTokenSource.CreateLinkedTokenSource(_lifetime.Token);
        Note = Strings.Get("Tray.WifiLooking");
        Problem = null;
        Tell();
        Settled = FollowAsync(_open.Token);
    }

    /// <summary>The panel is closed: nothing is read, and no name is kept.</summary>
    internal void Close()
    {
        _open?.Cancel();
        _open?.Dispose();
        _open = null;
        _found = [];
        Rows = [];
        Note = null;
        IsDenied = false;
        Tell();
    }

    /// <summary>Wi-Fi was switched or connected: the list is another one.</summary>
    internal void Refresh()
    {
        if (_open is null)
            return;
        Close();
        Open();
    }

    public void Dispose()
    {
        if (_disposed)
            return;
        Close();
        _disposed = true;
        _lifetime.Cancel();
        _lifetime.Dispose();
    }

    private async Task FollowAsync(CancellationToken ct)
    {
        try
        {
            for (var step = 0; ; step++)
            {
                Show(await _networks.ReadAsync(ct), isFirst: step == 0, ct);
                if (ct.IsCancellationRequested)
                    return;
                if (step % Steps.Length == 0)
                    await _networks.ScanAsync(ct); // a refusal is in the next reading too
                await _wait(step < Steps.Length ? Steps[step] : Later, ct);
            }
        }
        catch (OperationCanceledException)
        {
            // the panel was closed
        }
    }

    private void Show(Result<IReadOnlyList<WifiNetwork>> read, bool isFirst, CancellationToken ct)
    {
        if (ct.IsCancellationRequested)
            return;
        IsDenied = read.IsFailure && read.Error!.Code == ErrorCode.AccessDenied;
        _found = read.IsSuccess ? read.Value : [];
        Note = IsDenied ? Strings.Get("Tray.WifiDenied")
            : read.IsFailure || _found.Count > 0 ? null // off or no adapter: the line below the title says so
            : Strings.Get(isFirst ? "Tray.WifiLooking" : "Tray.WifiNone");
        Build();
    }

    private void Build()
    {
        Rows = [.. _found.Take(Most).Select(network => new WifiRow(network, network.Name == _joining, new RelayCommand(() => Choose(network))))];
        Tell();
    }

    private void Choose(WifiNetwork network)
    {
        if (network.IsConnected || _joining is not null)
            return;
        if (network.IsKnown)
            Settled = JoinAsync(network.Name);
        else
            _openWindows(SettingsPage.AvailableNetworks);
    }

    // It goes on when the panel is closed.
    private async Task JoinAsync(string name)
    {
        _joining = name;
        Problem = null;
        Build();
        var joined = await _networks.JoinAsync(name, _lifetime.Token);
        _joining = null;
        if (_disposed || _open is null)
            return;
        Refresh();
        Problem = joined.IsSuccess || joined.IsCancelled ? null : Strings.Get("Tray.WifiJoinFailed");
        Tell();
    }

    private void Tell() => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(null));
}

/// <summary>One network in the panel.</summary>
internal sealed class WifiRow(WifiNetwork network, bool isJoining, ICommand command)
{
    public string Name { get; } = network.Name;

    /// <summary>As many arcs as the signal is strong.</summary>
    public string Glyph { get; } = network.Signal switch
    {
        < 25 => "\uE872",
        < 50 => "\uE873",
        < 75 => "\uE874",
        _ => "\uE701"
    };

    public bool IsSecured { get; } = network.IsSecured;

    public bool IsConnected { get; } = network.IsConnected;

    public bool IsJoining { get; } = isJoining;

    public ICommand Command { get; } = command;

    public string AccessibleName { get; } = isJoining ? network.Name + ", " + Strings.Get("Tray.WifiJoining")
        : network.IsConnected ? Strings.Format("Tray.WifiRowConnected", network.Name)
        : Strings.Format(network.IsKnown ? "Tray.WifiRowKnown" : "Tray.WifiRowNew", network.Name, network.Signal);
}
