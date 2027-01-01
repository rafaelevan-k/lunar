using Lunar.Application.Notices;
using Lunar.Desktop.Resources;

namespace Lunar.Desktop.Shell;

/// <summary>The symbol and the words of each short notice (ADR-0038), as a pure function.</summary>
internal static class NoticeText
{
    public static PillMessage For(Notice notice)
    {
        ArgumentNullException.ThrowIfNull(notice);
        var percent = notice.Percent is { } value ? Strings.Format("Notice.Percent", value) : null;
        return notice.Kind switch
        {
            NoticeKind.ChargerConnected => new("\uE945", Strings.Get("Notice.Charger"), percent),
            NoticeKind.BatteryLow => new(notice.Percent <= 10 ? "\uE851" : "\uE852", Strings.Get("Notice.BatteryLow"), percent, IsWarning: true),
            NoticeKind.BluetoothConnected => new("\uE702", notice.Name ?? Strings.Get("Notice.BluetoothDevice"), Strings.Get("Notice.Connected")),
            NoticeKind.ConversionFinished => new("\uE8FB", Strings.Get("Notice.Converted"), Files(notice)),
            NoticeKind.ConversionFailed => new("\uE783", Strings.Get("Notice.NotConverted"), Files(notice), IsWarning: true),
            NoticeKind.Volume when notice.Muted => new("\uE74F", Strings.Get("Notice.Volume"), Strings.Get("Notice.Muted"), 0),
            NoticeKind.Volume => new("\uE767", Strings.Get("Notice.Volume"), percent, notice.Percent / 100.0),
            _ => new("\uE706", Strings.Get("Notice.Brightness"), percent, notice.Percent / 100.0)
        };
    }

    private static string Files(Notice notice) => notice.Count is 1 or null ? Strings.Get("Notice.OneFile") : Strings.Format("Notice.Files", notice.Count);
}
