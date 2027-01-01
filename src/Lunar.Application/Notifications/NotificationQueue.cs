namespace Lunar.Application.Notifications;

/// <summary>
/// The notifications that wait for their turn in the island (ADR-0045): first come, first shown, at most <see cref="MaxCount"/>, and none that waited
/// longer than <see cref="MaxWait"/>. What is dropped here is still in Windows' notification centre. Not thread-safe.
/// </summary>
public sealed class NotificationQueue
{
    public static readonly TimeSpan MaxWait = TimeSpan.FromMinutes(5);
    public const int MaxCount = 20;

    private readonly TimeProvider _time;
    private readonly Queue<(AppNotification Item, DateTimeOffset Since)> _waiting = new();

    public NotificationQueue(TimeProvider time)
    {
        ArgumentNullException.ThrowIfNull(time);
        _time = time;
    }

    /// <summary>How many wait, without those that waited too long.</summary>
    public int Count
    {
        get
        {
            DropExpired();
            return _waiting.Count;
        }
    }

    /// <summary>Adds one at the end; above <see cref="MaxCount"/> the oldest one goes.</summary>
    public void Add(AppNotification item)
    {
        ArgumentNullException.ThrowIfNull(item);
        DropExpired();
        _waiting.Enqueue((item, _time.GetUtcNow()));
        while (_waiting.Count > MaxCount)
            _waiting.Dequeue();
    }

    /// <summary>The next one, or null when none waits.</summary>
    public AppNotification? Take()
    {
        DropExpired();
        return _waiting.TryDequeue(out var next) ? next.Item : null;
    }

    public void Clear() => _waiting.Clear();

    private void DropExpired()
    {
        var now = _time.GetUtcNow();
        while (_waiting.TryPeek(out var oldest) && now - oldest.Since > MaxWait)
            _waiting.Dequeue();
    }
}
