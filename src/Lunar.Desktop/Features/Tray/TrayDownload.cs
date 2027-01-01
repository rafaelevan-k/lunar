using System.ComponentModel;
using System.Globalization;
using Lunar.Application.Abstractions.System;
using Lunar.Desktop.Resources;

namespace Lunar.Desktop.Features.Tray;

/// <summary>One download bar (FE-81): the browsers or Steam. Sizes count 1 MB as 1,048,576 bytes, as the browsers do; speeds are megabytes, never megabits.</summary>
internal sealed class TrayDownload(string place) : INotifyPropertyChanged
{
    private const double Mega = 1024 * 1024;
    private const double Giga = Mega * 1024;

    private DownloadProgress? _progress;
    private CultureInfo _culture = CultureInfo.InvariantCulture;

    public event PropertyChangedEventHandler? PropertyChanged;

    public bool IsShown => _progress is not null;

    /// <summary>Where, and how many when it is more than one.</summary>
    public string Title => _progress is { Count: > 1 } several ? Strings.Format("Tray.DownloadCount", place, several.Count) : place;

    /// <summary>There / total; only what is there when the total is not known.</summary>
    public string Amount => _progress is not { } progress ? string.Empty
        : progress.Total is { } total ? Strings.Format("Tray.DownloadOf", Size(progress.Done, total, withUnit: IsGiga(progress.Done) != IsGiga(total)), Size(total, total, withUnit: true))
        : Size(progress.Done, progress.Done, withUnit: true);

    public string Speed => _progress is not { } progress ? string.Empty
        : progress.IsPaused ? Strings.Get("Tray.DownloadPaused")
        : progress.BytesPerSecond is { } speed ? Strings.Format("Tray.Speed", Short(speed / Mega)) : "–";

    /// <summary>0 to 100; 0 when the total is not known.</summary>
    public double Percent => _progress is { Total: > 0 and var total, Done: var done } ? Math.Clamp(100.0 * done / total, 0, 100) : 0;

    /// <summary>It runs, but how much there is in all is not known.</summary>
    public bool IsUnknown => _progress is { Total: null };

    public bool IsPaused => _progress?.IsPaused == true;

    public string AccessibleName
    {
        get
        {
            if (_progress is not { } progress)
                return Title;
            var speed = progress.IsPaused ? Strings.Get("Tray.DownloadPaused") : progress.BytesPerSecond is { } value ? Strings.Format("Tray.SpeedInWords", Short(value / Mega)) : Strings.Get("Tray.SpeedUnknown");
            var done = Size(progress.Done, progress.Total ?? progress.Done, withUnit: true);
            return progress.Total is { } total ? Strings.Format("Tray.DownloadName", Title, done, Size(total, total, withUnit: true), speed) : Strings.Format("Tray.DownloadNameNoTotal", Title, done, speed);
        }
    }

    public void Show(DownloadProgress? progress, CultureInfo culture)
    {
        if (progress == _progress)
            return;
        (_progress, _culture) = (progress, culture);
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(null));
    }

    private static bool IsGiga(long bytes) => bytes >= Giga;

    // In the unit of the whole, unless nothing of it would be seen.
    private string Size(long bytes, long whole, bool withUnit)
    {
        var giga = IsGiga(whole) && IsGiga(bytes);
        var number = Short(bytes / (giga ? Giga : Mega));
        return !withUnit ? number : giga ? Strings.Format("Tray.Gigabyte", number) : Strings.Format("Tray.Megabyte", number);
    }

    // Three figures are enough, and the text keeps its width.
    private string Short(double value) => value.ToString(value < 9.995 ? "0.00" : value < 99.95 ? "0.0" : "0", _culture);
}
