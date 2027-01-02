using System.Globalization;
using System.Windows;
using System.Windows.Data;

namespace Lunar.Desktop.Features.Tray;

/// <summary>The panels that open from the icons of the tray (ADR-0050). Each name is also the key of its look in <see cref="FlyoutWindow"/>.</summary>
internal enum TrayFlyout
{
    Downloads,
    Bluetooth,
    Wifi,
    Volume,
    Battery,
    Calendar
}

/// <summary>Whether the panel that is open is the one of this icon.</summary>
internal sealed class IsOpenConverter : IValueConverter
{
    public static IsOpenConverter Instance { get; } = new();

    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture) => value is TrayFlyout open && parameter is TrayFlyout mine && open == mine;

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) => DependencyProperty.UnsetValue;
}

/// <summary>For what is only there while something is not so.</summary>
internal sealed class HiddenWhenTrueConverter : IValueConverter
{
    public static HiddenWhenTrueConverter Instance { get; } = new();

    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture) => value is true ? Visibility.Collapsed : Visibility.Visible;

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) => DependencyProperty.UnsetValue;
}
