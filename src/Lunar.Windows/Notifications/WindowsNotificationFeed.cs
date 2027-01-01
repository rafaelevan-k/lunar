using Lunar.Application.Abstractions.Diagnostics;
using Lunar.Application.Abstractions.System;
using Lunar.Application.Notifications;
using Lunar.Domain.Shared;
using Lunar.Windows.Media;

namespace Lunar.Windows.Notifications;

/// <summary>
/// <see cref="INotificationFeed"/> over Windows' notification list (ADR-0045). A timer that exists only between start and stop checks the number Windows
/// publishes; the list is read when it changed, every 30 seconds for safety, or every 3 seconds where there is no such number. Looks never overlap. The
/// log gets fixed event names and codes, never an app, an id or a text.
/// </summary>
public sealed class WindowsNotificationFeed : INotificationFeed
{
    internal static readonly TimeSpan Tick = TimeSpan.FromMilliseconds(300);
    internal static readonly TimeSpan SafetyPace = TimeSpan.FromSeconds(30);
    internal static readonly TimeSpan FallbackPace = TimeSpan.FromSeconds(3);
    internal static readonly TimeSpan SecondLook = TimeSpan.FromSeconds(1);
    internal static readonly TimeSpan AccessPace = TimeSpan.FromSeconds(60);

    private readonly INotificationBackend _backend;
    private readonly TimeProvider _time;
    private readonly IDiagnosticLog? _log;
    private readonly Lock _gate = new();
    private Run? _run;
    private bool _disposed;

    public WindowsNotificationFeed(IDiagnosticLog? log = null)
        : this(new WinRtNotificationBackend(), TimeProvider.System, log)
    {
    }

    internal WindowsNotificationFeed(INotificationBackend backend, TimeProvider time, IDiagnosticLog? log = null)
    {
        _backend = backend;
        _time = time;
        _log = log;
    }

    public event Action<AppNotification>? Arrived;

    /// <summary>The look that is under way, for tests.</summary>
    internal Task Work { get; private set; } = Task.CompletedTask;

    public Result Start()
    {
        lock (_gate)
        {
            if (_disposed)
                return Result.Failure(new OperationError(ErrorCode.InvalidInput, "The notification feed is closed."));
            if (_run is not null)
                return Result.Success();

            var run = new Run();
            _run = run;
            run.Timer = _time.CreateTimer(_ => OnTick(run), null, TimeSpan.Zero, Tick);
            return Result.Success();
        }
    }

    public void Stop()
    {
        Run? run;
        lock (_gate)
        {
            run = _run;
            _run = null;
        }

        run?.End();
    }

    public void Dispose()
    {
        lock (_gate)
            _disposed = true;
        Stop();
    }

    private void OnTick(Run run)
    {
        if (run.Token.IsCancellationRequested || Interlocked.Exchange(ref run.Busy, 1) != 0)
            return;
        Work = StepAsync(run);
    }

    private async Task StepAsync(Run run)
    {
        try
        {
            await LookAsync(run).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException && run.Token.IsCancellationRequested)
        {
            // Stopped meanwhile.
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            // One line for a row of failures. The permission is checked again too: taking it away looks like a failure.
            if (!run.Failed)
                Log(DiagnosticLevel.Warning, "notifications.read.failed", "Look", ex is UnauthorizedAccessException ? ErrorCode.AccessDenied : ErrorCode.IoFailure, ex.GetType());
            run.Failed = true;
            run.FailedAt = _time.GetTimestamp();
            run.Allowed = false;
            run.AccessAt = null;
        }
        finally
        {
            Volatile.Write(ref run.Busy, 0);
        }
    }

    private async Task LookAsync(Run run)
    {
        if (run.Failed && !Passed(run.FailedAt, FallbackPace))
            return;
        if (!run.Allowed && !await MayReadAsync(run).ConfigureAwait(false))
            return;

        // Before the list: what comes while the list is read changes the number once more.
        var stamp = _backend.ReadStamp();
        var changed = stamp is not null && stamp != run.Stamp;
        if (run.Known is not null && !changed && !Passed(run.LookedAt, stamp is null ? FallbackPace : run.LookAgain ? SecondLook : SafetyPace))
            return;

        if (_backend.GetAccess() != NotificationAccess.Allowed)
        {
            // Taken away meanwhile: the list would only look empty.
            run.Allowed = false;
            run.AccessAt = null;
            return;
        }

        run.LookedAt = _time.GetTimestamp();
        var listed = await _backend.ListAsync(run.Token).ConfigureAwait(false);
        run.Token.ThrowIfCancellationRequested();
        var known = run.Known;
        run.Known = [.. listed.Select(entry => entry.Id)]; // no larger than what Windows still lists
        run.Stamp = stamp;
        run.Failed = false;
        if (known is null)
            return; // what was there at the start is not news

        // At most as many as could ever wait for the island.
        var fresh = listed.Where(entry => !known.Contains(entry.Id)).OrderBy(entry => entry.At).ThenBy(entry => entry.Id).TakeLast(NotificationQueue.MaxCount).ToList();
        run.LookAgain = changed && fresh.Count == 0; // the number can be ahead of the list
        foreach (var entry in fresh)
            await ReportAsync(run, entry).ConfigureAwait(false);
    }

    private async Task<bool> MayReadAsync(Run run)
    {
        if (run.AccessAt is not null && !Passed(run.AccessAt.Value, AccessPace))
            return false;
        run.AccessAt = _time.GetTimestamp();

        var access = _backend.GetAccess();
        if (access != NotificationAccess.Allowed && !run.Asked)
        {
            run.Asked = true;
            access = await _backend.RequestAccessAsync(run.Token).ConfigureAwait(false);
        }

        run.Allowed = access == NotificationAccess.Allowed;
        if (!run.Allowed && !run.Refused)
            Log(DiagnosticLevel.Warning, "notifications.access.denied", "Start", ErrorCode.AccessDenied);
        run.Refused = !run.Allowed;
        if (run.Refused)
            run.Known = null; // what came until it is allowed again is not news then
        return run.Allowed;
    }

    private async Task ReportAsync(Run run, INotificationEntry entry)
    {
        AppNotification? item;
        try
        {
            item = ToItem(entry, await entry.ReadAsync(run.Token).ConfigureAwait(false));
        }
        catch (Exception ex) when (ex is not OutOfMemoryException && !run.Token.IsCancellationRequested)
        {
            Log(DiagnosticLevel.Warning, "notifications.entry.failed", "Read", ErrorCode.IoFailure, ex.GetType());
            return;
        }

        run.Token.ThrowIfCancellationRequested();
        if (item is null)
            return;
        try
        {
            Arrived?.Invoke(item);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            Log(DiagnosticLevel.Error, "notifications.handler.failed", "Notify", ErrorCode.Unexpected, ex.GetType());
        }
    }

    internal static AppNotification? ToItem(INotificationEntry entry, NotificationContent? content)
    {
        if (content is null || IsLunar(content))
            return null;
        var title = NotificationText.Clean(content.Title, NotificationText.MaxTitle);
        var body = NotificationText.Clean(content.Body, NotificationText.MaxBody);
        if (title.Length == 0 && body.Length == 0)
            return null;

        var appId = string.IsNullOrWhiteSpace(content.AppId) ? null : content.AppId;
        var name = NotificationText.Clean(content.AppName, NotificationText.MaxName);
        if (name.Length == 0)
            name = NotificationText.Clean(NameFromId(appId), NotificationText.MaxName);
        var icon = content.Icon is { Length: > 0 and <= WinRtNotificationBackend.MaxIconBytes } ? content.Icon : null;
        return new AppNotification(entry.Id, appId, name, title, body, icon, entry.At);
    }

    // A program without a package is known by its path: only the file's name says something to a person.
    private static string? NameFromId(string? appId)
    {
        var name = MediaSnapshotMapper.FriendlyAppName(appId);
        return name is null ? null : name[(name.LastIndexOf('\\') + 1)..];
    }

    private static bool IsLunar(NotificationContent content) =>
        string.Equals(NameFromId(content.AppId), "Lunar.Desktop", StringComparison.OrdinalIgnoreCase)
        || (content.AppId is null && string.Equals(content.AppName, "Lunar", StringComparison.OrdinalIgnoreCase));

    private bool Passed(long since, TimeSpan pace) => _time.GetElapsedTime(since) >= pace;

    private void Log(DiagnosticLevel level, string eventId, string operation, ErrorCode error, Type? exception = null) =>
        _log?.Write(new DiagnosticEvent(level, eventId, "Notifications", operation, error, ExceptionType: exception));

    /// <summary>One period between start and stop. Only the one look at a time (<see cref="Busy"/>) uses what is in it.</summary>
    private sealed class Run
    {
        private readonly CancellationTokenSource _stop = new(); // no timer and no wait handle, so nothing to release
        public int Busy;

        public CancellationToken Token => _stop.Token;

        public ITimer? Timer { get; set; }

        public HashSet<uint>? Known { get; set; }

        public uint? Stamp { get; set; }

        public bool LookAgain { get; set; }

        public long LookedAt { get; set; }

        public bool Allowed { get; set; }

        public bool Asked { get; set; }

        public bool Refused { get; set; }

        public long? AccessAt { get; set; }

        public bool Failed { get; set; }

        public long FailedAt { get; set; }

        public void End()
        {
            _stop.Cancel();
            Timer?.Dispose();
        }
    }
}
