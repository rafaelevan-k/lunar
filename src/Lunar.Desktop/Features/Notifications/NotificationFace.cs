using System.Windows.Media;
using Lunar.Application.Notifications;
using Lunar.Desktop.Features.MediaControls;
using Lunar.Desktop.Resources;

namespace Lunar.Desktop.Features.Notifications;

/// <summary>
/// What the card says for one notification (ADR-0045). It holds private text, so it is dropped with the card and never logged. The text and the icon
/// come from other apps and are untrusted: the text is cleaned and cut short, the icon decoded small.
/// </summary>
internal sealed record NotificationFace(string App, string Title, string Body, ImageSource? Icon)
{
    /// <summary>The whole card for a screen reader.</summary>
    public string Spoken => string.Join(", ", new[] { App, Title, Body }.Where(part => part.Length > 0));

    // A record prints its values; what someone wrote must not reach a log that way.
    public override string ToString() => nameof(NotificationFace);

    /// <param name="showContent">False shows only which app it is from.</param>
    internal static NotificationFace For(AppNotification notification, bool showContent)
    {
        ArgumentNullException.ThrowIfNull(notification);
        var icon = ArtworkDecoder.Decode(notification.Icon);
        var app = NotificationText.Clean(notification.AppName, NotificationText.MaxName);
        var title = showContent ? NotificationText.Clean(notification.Title, NotificationText.MaxTitle) : string.Empty;
        var body = showContent ? NotificationText.Clean(notification.Body, NotificationText.MaxBody) : string.Empty;
        return title.Length == 0 && body.Length == 0
            ? new NotificationFace(string.Empty, app, Strings.Get("Notification.New"), icon)
            : new NotificationFace(app, title, body, icon);
    }
}
