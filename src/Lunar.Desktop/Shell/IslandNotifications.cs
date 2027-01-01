using System.ComponentModel;
using System.Windows.Input;
using Lunar.Application.Abstractions.System;
using Lunar.Application.Notifications;
using Lunar.Application.Settings;
using Lunar.Desktop.Accessibility;
using Lunar.Desktop.Features.Notifications;
using Lunar.Desktop.Resources;

namespace Lunar.Desktop.Shell;

/// <summary>
/// Windows' notifications in the island (ADR-0045). Each one opens the closed island as a small card for 5 seconds, or 3 while more wait; the next one
/// drops into the same card, so they never collide, and after the last one the island closes.
/// <list type="bullet">
/// <item>While the island is open, hidden or moving, or a translation runs, or files hover over it, they wait. A recording does not hold them back.</item>
/// <item>The pointer over the card holds it. A click opens the app it came from.</item>
/// <item>The user closes the island, or opens all pages: what waits is dropped, and the island is the user's again.</item>
/// <item>With the setting off nothing is read. Nothing of a notification is stored or logged, and the card forgets it when it closes.</item>
/// </list>
/// UI thread only; the feed's event is marshalled through <c>post</c>.
/// </summary>
internal sealed class IslandNotifications : IDisposable
{
    internal static readonly TimeSpan ShownFor = TimeSpan.FromSeconds(5);
    internal static readonly TimeSpan ShownForWhileMoreWait = TimeSpan.FromSeconds(3);
    internal static readonly TimeSpan ExplainedFor = TimeSpan.FromSeconds(8);
    internal static readonly TimeSpan AfterPointer = TimeSpan.FromSeconds(1.5);

    /// <summary>Between the closing of the island and the next opening, and before another try when something was in the way.</summary>
    internal static readonly TimeSpan Pause = TimeSpan.FromMilliseconds(400);

    private readonly IslandViewModel _island;
    private readonly IslandActivityController _activity;
    private readonly IslandShellView _shell;
    private readonly NotificationCard _card;
    private readonly INotificationFeed _feed;
    private readonly NotificationQueue _queue;
    private readonly SettingsService _settings;
    private readonly Func<CancellationToken, Task<bool>> _wantsSilence;
    private readonly Action _playSound;
    private readonly Action<string> _openApp;
    private readonly Func<bool> _isHidden;
    private readonly Func<bool> _isDropping;
    private readonly IOneShotTimer _timer;
    private readonly TimeProvider _time;
    private readonly Action<Action> _post;
    private readonly CancellationTokenSource _life = new();
    private readonly Queue<AppNotification> _arrived = new();
    private AppNotification? _shown;
    private AppNotification? _pending; // taken from the queue, but the island did not open
    private bool _checking;
    private bool _listening;
    private bool _explaining;
    private bool _explained;
    private bool _ownClose;
    private bool _held;
    private TimeSpan _seen;
    private long? _since;
    private bool _disposed;

    /// <param name="wantsSilence">The user is in a focus session or turned on Do Not Disturb.</param>
    /// <param name="playSound">Windows' own notification sound.</param>
    /// <param name="openApp">Opens an app by its id.</param>
    /// <param name="isHidden">The island is not on screen (full screen, Duplicate mode).</param>
    /// <param name="isDropping">Files hover over the closed island (ADR-0042).</param>
    public IslandNotifications(
        IslandViewModel island,
        IslandActivityController activity,
        IslandShellView shell,
        NotificationCard card,
        INotificationFeed feed,
        NotificationQueue queue,
        SettingsService settings,
        Func<CancellationToken, Task<bool>> wantsSilence,
        Action playSound,
        Action<string> openApp,
        Func<bool> isHidden,
        Func<bool> isDropping,
        IOneShotTimer timer,
        TimeProvider time,
        Action<Action> post)
    {
        ArgumentNullException.ThrowIfNull(island);
        ArgumentNullException.ThrowIfNull(activity);
        ArgumentNullException.ThrowIfNull(shell);
        ArgumentNullException.ThrowIfNull(card);
        ArgumentNullException.ThrowIfNull(feed);
        ArgumentNullException.ThrowIfNull(queue);
        ArgumentNullException.ThrowIfNull(settings);
        ArgumentNullException.ThrowIfNull(wantsSilence);
        ArgumentNullException.ThrowIfNull(playSound);
        ArgumentNullException.ThrowIfNull(openApp);
        ArgumentNullException.ThrowIfNull(isHidden);
        ArgumentNullException.ThrowIfNull(isDropping);
        ArgumentNullException.ThrowIfNull(timer);
        ArgumentNullException.ThrowIfNull(time);
        ArgumentNullException.ThrowIfNull(post);
        _island = island;
        _activity = activity;
        _shell = shell;
        _card = card;
        _feed = feed;
        _queue = queue;
        _settings = settings;
        _wantsSilence = wantsSilence;
        _playSound = playSound;
        _openApp = openApp;
        _isHidden = isHidden;
        _isDropping = isDropping;
        _timer = timer;
        _time = time;
        _post = post;
        _feed.Arrived += OnArrived;
        _island.PropertyChanged += OnIslandChanged;
        _activity.Changed += OnActivityChanged;
        _settings.Changed += OnSettingsChanged;
        _card.Clicked += OnClicked;
        _card.MouseEnter += OnPointerEntered;
        _card.MouseLeave += OnPointerLeft;
        Listen();
    }

    /// <summary>The notification on screen, or null. The explanation counts as one.</summary>
    internal AppNotification? Shown => _shown;

    public void Dispose()
    {
        if (_disposed)
            return;
        _disposed = true;
        _feed.Arrived -= OnArrived;
        _island.PropertyChanged -= OnIslandChanged;
        _activity.Changed -= OnActivityChanged;
        _settings.Changed -= OnSettingsChanged;
        _card.Clicked -= OnClicked;
        _card.MouseEnter -= OnPointerEntered;
        _card.MouseLeave -= OnPointerLeft;
        _life.Cancel();
        _life.Dispose();
        _feed.Stop();
        _listening = false;
        _timer.Dispose();
        Forget();
        _shown = null;
        _card.Clear();
    }

    /// <summary>Something that was in the way may have gone, such as a full-screen app: shows what waits, if it can.</summary>
    public void TryAgain()
    {
        if (!_disposed && _shown is null && IsWaiting)
            _timer.Schedule(Pause, TryShow);
    }

    private bool IsWaiting => _pending is not null || _queue.Count > 0;

    private bool MayShow => _listening && !_isHidden() && _activity.Current != IslandActivity.Translating;

    // ---- arriving ------------------------------------------------------------------------------------------------------

    // Raised on the feed's own thread.
    private void OnArrived(AppNotification notification) => _post(() =>
    {
        if (_disposed || !_listening)
            return;
        _arrived.Enqueue(notification);
        if (!_checking)
            _ = CheckAsync(_life.Token);
    });

    // One after the other, so they keep their order.
    private async Task CheckAsync(CancellationToken ct)
    {
        _checking = true;
        try
        {
            while (_arrived.TryDequeue(out var notification))
            {
                var silent = await _wantsSilence(ct);
                if (_disposed)
                    return;
                if (!silent && _listening)
                    Add(notification);
            }
        }
        catch (OperationCanceledException)
        {
            // Lunar is closing.
        }
        finally
        {
            _checking = false;
        }
    }

    private void Add(AppNotification notification)
    {
        _queue.Add(notification);
        if (_shown is null)
            TryShow();
        else if (_since is not null)
            Count(TimeSpan.Zero); // it has less time now
    }

    // ---- showing -------------------------------------------------------------------------------------------------------

    private void TryShow()
    {
        if (_disposed || _shown is not null || !IsWaiting || !MayShow || _island.State != IslandVisualState.Idle)
            return; // the island, the activity or the setting says when it can be tried again
        if (_isDropping())
        {
            _timer.Schedule(Pause, TryShow);
            return;
        }

        _timer.Cancel();
        if (Take() is not { } next)
            return;
        Put(next, drop: false); // before it opens, so the window is measured with it
        if (_island.OpenCard(IslandActivity.Notification))
        {
            Say();
            return;
        }

        _shown = null;
        _card.Clear();
        if (_explaining)
            _explaining = false; // not seen, so it is explained at the next try
        else
            _pending = next;
        _timer.Schedule(Pause, TryShow);
    }

    // The explanation comes before the first notification, and only then.
    private AppNotification? Take()
    {
        _explaining = false;
        if (!_explained && _settings.Current.Notifications is { Explained: false, HideBanners: true })
        {
            _explaining = true;
            return new AppNotification(0, null, "Lunar", Strings.Get("Notification.ExplainTitle"), Strings.Get("Notification.ExplainText"), null, _time.GetUtcNow());
        }

        if (_pending is not { } waiting)
            return _queue.Take();
        _pending = null;
        return waiting;
    }

    private void Put(AppNotification next, bool drop)
    {
        _shown = next;
        _seen = TimeSpan.Zero;
        _since = null;
        _card.Show(NotificationFace.For(next, _explaining || _settings.Current.Notifications.ShowContent), drop);
    }

    private void Say()
    {
        if (_explaining)
        {
            _explained = true;
            _ = _settings.UpdateAsync(s => s with { Notifications = s.Notifications with { Explained = true } }, _life.Token);
        }

        if (_activity.Current != IslandActivity.Recording)
            _playSound();
        if (_card.Face is { } face)
            LiveAnnouncer.Announce(_shell, face.Spoken, "Lunar.Notification");
    }

    // Its time is over.
    private void Next()
    {
        if (_disposed || _shown is null)
            return;
        Stop();
        if (!MayShow || !IsWaiting || Take() is not { } next)
        {
            Close();
            return;
        }

        Put(next, drop: true);
        Say();
        if (!_held)
            Count(TimeSpan.Zero);
    }

    private void Close()
    {
        if (_disposed || _shown is null || !_island.IsExpanded)
            return;
        _ownClose = true;
        if (_island.Collapse())
            return;
        _ownClose = false;
        _timer.Schedule(Pause, Close); // a dialog of Lunar is open
    }

    private void Forget()
    {
        _arrived.Clear();
        _queue.Clear();
        _pending = null;
    }

    // ---- time ----------------------------------------------------------------------------------------------------------

    private TimeSpan Limit => _explaining ? ExplainedFor : IsWaiting ? ShownForWhileMoreWait : ShownFor;

    private void Count(TimeSpan atLeast)
    {
        Stop();
        var left = Limit - _seen;
        _since = _time.GetTimestamp();
        _timer.Schedule(left > atLeast ? left : atLeast, Next);
    }

    private void Stop()
    {
        _timer.Cancel();
        if (_since is { } since)
            _seen += _time.GetElapsedTime(since);
        _since = null;
    }

    private void OnPointerEntered(object sender, MouseEventArgs e)
    {
        _held = true;
        if (_shown is not null && _since is not null)
            Stop();
    }

    private void OnPointerLeft(object sender, MouseEventArgs e)
    {
        _held = false;
        if (_shown is not null && _island.IsExpanded && _since is null && !_ownClose)
            Count(AfterPointer);
    }

    // ---- the user and the island ----------------------------------------------------------------------------------------

    // What waits goes on: the user took care of this one only.
    private void OnClicked()
    {
        if (_shown is not { } shown || !_island.IsExpanded)
            return;
        Stop();
        if (shown.AppId is { Length: > 0 } app)
            _openApp(app);
        Close();
    }

    private void OnIslandChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(IslandViewModel.Card))
        {
            // All pages were opened from the card: the island is the user's now.
            if (_shown is not null && _island.IsExpanded && _island.Card != IslandActivity.Notification)
            {
                Stop();
                Forget();
                _shown = null;
                _held = false;
                _card.Clear();
            }

            return;
        }

        if (e.PropertyName != nameof(IslandViewModel.State))
            return;
        switch (_island.State)
        {
            case IslandVisualState.Expanding:
                _ownClose = false; // also when the user turns the closing around: then it stays for its whole time once more
                break;
            case IslandVisualState.Expanded or IslandVisualState.Busy:
                if (_shown is not null && _since is null && !_held && !_ownClose)
                    Count(TimeSpan.Zero);
                break;
            case IslandVisualState.Collapsing:
                if (_shown is null)
                    break;
                Stop();
                _seen = TimeSpan.Zero;
                if (!_ownClose && !_isHidden())
                    Forget(); // closed by hand
                break;
            default:
                _ownClose = false;
                _held = false;
                if (_shown is not null)
                {
                    _shown = null;
                    _card.Clear();
                }

                TryAgain(); // after a moment: the island is still telling everyone that it has closed
                break;
        }
    }

    private void OnActivityChanged(object? sender, EventArgs e) => TryAgain();

    private void OnSettingsChanged(object? sender, SettingsChangedEventArgs e)
    {
        if (e.Previous.Notifications != e.Current.Notifications)
            _post(Listen);
    }

    private void Listen()
    {
        if (_disposed || _settings.Current.Notifications.Enabled == _listening)
            return;
        if (!_listening)
        {
            _listening = _feed.Start().IsSuccess; // the adapter has logged a failure; the next change of the setting tries again
            return;
        }

        _listening = false;
        _feed.Stop();
        Forget();
        if (_shown is null)
            _timer.Cancel();
        else if (_island.IsExpanded)
            Next(); // nothing waits, so it closes
    }
}
