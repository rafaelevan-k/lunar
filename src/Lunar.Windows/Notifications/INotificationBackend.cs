namespace Lunar.Windows.Notifications;

/// <summary>What Windows allows; "not asked yet" counts as <see cref="Unspecified"/>.</summary>
internal enum NotificationAccess
{
    Unspecified,
    Allowed,
    Denied
}

/// <summary>What one notification says, as Windows gives it: not checked, cleaned or cut yet.</summary>
internal sealed record NotificationContent(string? AppId, string? AppName, string? Title, string? Body, byte[]? Icon)
{
    public override string ToString() => nameof(NotificationContent); // never the text
}

/// <summary>One notification in Windows' list. Reading what it says costs more than listing it, so that happens for new ones only.</summary>
internal interface INotificationEntry
{
    uint Id { get; }

    DateTimeOffset At { get; }

    /// <summary>Null when it has no text that can be shown. Throws what Windows throws.</summary>
    Task<NotificationContent?> ReadAsync(CancellationToken ct);
}

/// <summary>Windows' side of the feed; tests replace it. Every call may throw what Windows throws.</summary>
internal interface INotificationBackend
{
    /// <summary>A number that changes with every notification, or null when Windows does not publish it. Costs microseconds.</summary>
    uint? ReadStamp();

    NotificationAccess GetAccess();

    Task<NotificationAccess> RequestAccessAsync(CancellationToken ct);

    Task<IReadOnlyList<INotificationEntry>> ListAsync(CancellationToken ct);
}
