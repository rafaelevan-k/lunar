using System.ComponentModel;
using System.Globalization;
using Lunar.Desktop.Resources;

namespace Lunar.Desktop.Features.Tray;

/// <summary>One of the three rings (FE-73): a short name, a number and both in words.</summary>
internal sealed class TrayLoad(string name, Func<string> longName) : INotifyPropertyChanged
{
    private const double High = 90;

    public event PropertyChangedEventHandler? PropertyChanged;

    public string Name { get; } = name;

    /// <summary>In whole percent; null when Windows does not tell it.</summary>
    public double? Percent { get; private set; }

    /// <summary>A dash when there is no value, never 0 %.</summary>
    public string Text => Percent is { } percent ? percent.ToString("0", CultureInfo.InvariantCulture) + "%" : "–";

    public string AccessibleName => Percent is { } percent ? Strings.Format("Tray.Load", longName(), (int)percent) : Strings.Format("Tray.LoadUnknown", longName());

    /// <summary>Almost all of it is in use.</summary>
    public bool IsHigh => Percent >= High;

    public void Show(double? percent)
    {
        var whole = percent is { } value ? Math.Round(Math.Clamp(value, 0, 100)) : (double?)null;
        if (whole == Percent)
            return;
        Percent = whole;
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(null));
    }
}
