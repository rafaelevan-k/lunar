using System.ComponentModel;
using System.Globalization;
using Lunar.Application.Abstractions.System;
using Lunar.Application.System.Models;
using Lunar.Desktop.Features.SystemControls;
using Lunar.Desktop.Resources;

namespace Lunar.Desktop.Features.Tray;

/// <summary>
/// The Bluetooth icon of the tray and the devices behind it (ADR-0050, FE-85). While something is connected the icon is that device, with its battery when
/// Windows knows it. Names are only shown. UI thread only.
/// </summary>
internal sealed class TrayBluetooth : INotifyPropertyChanged, IDisposable
{
    private readonly IBluetoothDevices _source;
    private readonly SystemPageViewModel _controls;
    private readonly Action<Action> _post;
    private bool _running;

    /// <param name="source">Used by nobody else: it is started and stopped here.</param>
    public TrayBluetooth(IBluetoothDevices source, SystemPageViewModel controls, Action<Action> post)
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(controls);
        ArgumentNullException.ThrowIfNull(post);
        _source = source;
        _controls = controls;
        _post = post;
        _controls.PropertyChanged += OnControls;
    }

    public event PropertyChangedEventHandler? PropertyChanged;

    /// <summary>This PC has a Bluetooth radio.</summary>
    public bool IsThere => _controls.BluetoothRadio is { Capability: not (CapabilityStatus.Unsupported or CapabilityStatus.Unavailable), Radio: not (RadioState.Unavailable or RadioState.Unknown) };

    public bool IsOff => _controls.BluetoothRadio?.Radio == RadioState.Disabled;

    public IReadOnlyList<TrayDevice> Devices { get; private set; } = [];

    public bool IsConnected => Devices.Count > 0;

    public string Glyph => IsConnected ? Devices[0].Glyph : TrayDevice.Symbol(DeviceKind.Other);

    /// <summary>The battery of the device that the icon shows; empty when it is not known.</summary>
    public string BatteryText => IsConnected ? Devices[0].BatteryText : string.Empty;

    public bool HasBattery => BatteryText.Length > 0;

    public string Name => IsOff ? Strings.Get("Tray.BluetoothOff")
        : !IsConnected ? Strings.Get("Tray.BluetoothIdle")
        : Devices[0].Battery is { } percent ? Strings.Format("Tray.BluetoothDeviceBattery", Devices[0].Title, percent)
        : Strings.Format("Tray.BluetoothDevice", Devices[0].Title);

    internal void Resume()
    {
        if (_running)
            return;
        _running = true;
        _source.Changed += OnChanged;
        _source.Start(); // a failure is the same as nothing connected
    }

    internal void Pause()
    {
        if (!_running)
            return;
        _running = false;
        _source.Changed -= OnChanged;
        _source.Stop();
        Show([]); // it begins with nothing again
    }

    public void Dispose()
    {
        Pause();
        _controls.PropertyChanged -= OnControls;
        _source.Dispose();
    }

    private void OnChanged(IReadOnlyList<ConnectedDevice> devices) => _post(() =>
    {
        if (_running)
            Show(devices);
    });

    private void Show(IReadOnlyList<ConnectedDevice> devices)
    {
        Devices = [.. devices.Select(device => new TrayDevice(device))];
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(null));
    }

    private void OnControls(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(SystemPageViewModel.BluetoothRadio))
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(null));
    }
}

/// <summary>One connected device in the panel.</summary>
internal sealed class TrayDevice(ConnectedDevice device)
{
    public string Title { get; } = device.Name ?? KindName(device.Kind);

    public string Glyph { get; } = Symbol(device.Kind);

    public int? Battery { get; } = device.BatteryPercent;

    public string BatteryText { get; } = device.BatteryPercent is { } percent ? percent.ToString(CultureInfo.InvariantCulture) + "%" : string.Empty;

    public string AccessibleName => Battery is { } percent ? Strings.Format("Tray.DeviceRowBattery", Title, percent) : Strings.Format("Tray.DeviceRow", Title);

    // For a device that tells no name.
    private static string KindName(DeviceKind kind) => kind switch
    {
        DeviceKind.Headphones => Strings.Get("Tray.KindHeadphones"),
        DeviceKind.Speaker => Strings.Get("Tray.KindSpeaker"),
        DeviceKind.Controller => Strings.Get("Tray.KindController"),
        DeviceKind.Keyboard => Strings.Get("Tray.KindKeyboard"),
        DeviceKind.Mouse => Strings.Get("Tray.KindMouse"),
        DeviceKind.Pen => Strings.Get("Tray.KindPen"),
        DeviceKind.Watch => Strings.Get("Tray.KindWatch"),
        DeviceKind.Phone => Strings.Get("Tray.KindPhone"),
        DeviceKind.Computer => Strings.Get("Tray.KindComputer"),
        _ => Strings.Get("Tray.KindOther")
    };

    /// <summary>From Windows' own symbol font. What has no symbol there keeps the one of Bluetooth.</summary>
    internal static string Symbol(DeviceKind kind) => kind switch
    {
        DeviceKind.Headphones => "\uE7F6",
        DeviceKind.Speaker => "\uE7F5",
        DeviceKind.Controller => "\uE7FC",
        DeviceKind.Keyboard => "\uE765",
        DeviceKind.Mouse => "\uE962",
        DeviceKind.Pen => "\uE76D",
        DeviceKind.Phone => "\uE8EA",
        DeviceKind.Computer => "\uE7F8",
        _ => "\uE702"
    };
}
