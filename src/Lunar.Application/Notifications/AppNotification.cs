namespace Lunar.Application.Notifications;

/// <summary>
/// One Windows notification as the island shows it (ADR-0045). The text is personal: it lives in memory until its card has gone and is never stored,
/// logged or sent.
/// </summary>
/// <param name="Id">The number Windows gave it.</param>
/// <param name="AppId">The app's user-model id, to open the app; null when Windows did not tell.</param>
/// <param name="AppName">The app's name; empty when unknown.</param>
/// <param name="Title">The first line; may be empty when there is a body.</param>
/// <param name="Body">The other lines as one; may be empty when there is a title.</param>
/// <param name="Icon">The app's icon as an encoded picture, or null.</param>
/// <param name="At">When it was created.</param>
public sealed record AppNotification(uint Id, string? AppId, string AppName, string Title, string Body, byte[]? Icon, DateTimeOffset At)
{
    // A record prints its values; what someone wrote must not reach a log that way.
    public override string ToString() => nameof(AppNotification);
}
