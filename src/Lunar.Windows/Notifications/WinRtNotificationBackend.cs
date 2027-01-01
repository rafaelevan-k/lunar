using System.Runtime.InteropServices;
using Windows.Foundation;
using Windows.Storage.Streams;
using Windows.UI.Notifications;
using Windows.UI.Notifications.Management;

namespace Lunar.Windows.Notifications;

/// <summary>
/// The real notification list (ADR-0045, proved on build 26300). Windows refuses its "changed" event to a program without a package, so the count that the
/// shell publishes is used as the sign to look. That state is undocumented and is only ever read, like the one in <see cref="Focus.ComQuietHoursBackend"/>.
/// Nothing is removed from Windows' list and nothing in it is changed.
/// </summary>
internal sealed class WinRtNotificationBackend : INotificationBackend
{
    internal const int MaxIconBytes = 256 * 1024;
    private const ulong CountState = 0x0D83063EA3BC1035;
    private static readonly TimeSpan IconTimeout = TimeSpan.FromSeconds(2);
    private static readonly Size IconSize = new(64, 64);

    private readonly byte[] _count = new byte[64]; // only the stamp is used, so it does not matter who wrote this last

    public uint? ReadStamp()
    {
        var name = CountState;
        var size = _count.Length;
        try
        {
            return NtQueryWnfStateData(ref name, 0, 0, out var stamp, _count, ref size) == 0 && stamp != 0 ? stamp : null;
        }
        catch (Exception ex) when (ex is EntryPointNotFoundException or DllNotFoundException)
        {
            return null; // a Windows without it
        }
    }

    public NotificationAccess GetAccess() => Map(UserNotificationListener.Current.GetAccessStatus());

    public async Task<NotificationAccess> RequestAccessAsync(CancellationToken ct) =>
        Map(await UserNotificationListener.Current.RequestAccessAsync().AsTask(ct).ConfigureAwait(false));

    public async Task<IReadOnlyList<INotificationEntry>> ListAsync(CancellationToken ct)
    {
        var listed = await UserNotificationListener.Current.GetNotificationsAsync(NotificationKinds.Toast).AsTask(ct).ConfigureAwait(false);
        var entries = new List<INotificationEntry>(listed.Count);
        foreach (var notification in listed)
        {
            try
            {
                entries.Add(new Entry(notification));
            }
            catch (Exception ex) when (IsWindowsFailure(ex))
            {
                // It went away while the list was read.
            }
        }

        return entries;
    }

    private static NotificationAccess Map(UserNotificationListenerAccessStatus status) => status switch
    {
        UserNotificationListenerAccessStatus.Allowed => NotificationAccess.Allowed,
        UserNotificationListenerAccessStatus.Denied => NotificationAccess.Denied,
        _ => NotificationAccess.Unspecified
    };

    private static bool IsWindowsFailure(Exception ex) =>
        ex is COMException or InvalidOperationException or ArgumentException or IOException or UnauthorizedAccessException or InvalidCastException
            or NotSupportedException or NotImplementedException or NullReferenceException or KeyNotFoundException;

    // DllImport rather than LibraryImport: the generator would require AllowUnsafeBlocks for the whole project.
    [DllImport("ntdll.dll")]
    private static extern int NtQueryWnfStateData(ref ulong stateName, nint typeId, nint explicitScope, out uint changeStamp, byte[] buffer, ref int bufferSize);

    private sealed class Entry : INotificationEntry
    {
        private readonly UserNotification _notification;

        public Entry(UserNotification notification)
        {
            _notification = notification;
            Id = notification.Id;
            At = notification.CreationTime;
        }

        public uint Id { get; }

        public DateTimeOffset At { get; }

        public async Task<NotificationContent?> ReadAsync(CancellationToken ct)
        {
            var texts = _notification.Notification?.Visual?.GetBinding(KnownNotificationBindings.ToastGeneric)?.GetTextElements();
            if (texts is null || texts.Count == 0)
                return null;

            var title = texts[0].Text;
            var body = string.Join('\n', texts.Skip(1).Select(text => text.Text));
            var appId = Optional(() => _notification.AppInfo?.AppUserModelId);
            var appName = Optional(() => _notification.AppInfo?.DisplayInfo?.DisplayName);
            return new NotificationContent(appId, appName, title, body, await ReadIconAsync(ct).ConfigureAwait(false));
        }

        private async Task<byte[]?> ReadIconAsync(CancellationToken ct)
        {
            using var limit = CancellationTokenSource.CreateLinkedTokenSource(ct);
            limit.CancelAfter(IconTimeout);
            try
            {
                if (_notification.AppInfo?.DisplayInfo?.GetLogo(IconSize) is not { } logo)
                    return null;
                using var stream = await logo.OpenReadAsync().AsTask(limit.Token).ConfigureAwait(false);
                var size = stream.Size;
                if (size is 0 or > MaxIconBytes)
                    return null;
                using var reader = new DataReader(stream);
                await reader.LoadAsync((uint)size).AsTask(limit.Token).ConfigureAwait(false);
                var bytes = new byte[size];
                reader.ReadBytes(bytes);
                return bytes;
            }
            catch (OperationCanceledException) when (!ct.IsCancellationRequested)
            {
                return null; // too slow: the card goes without it
            }
            catch (Exception ex) when (IsWindowsFailure(ex))
            {
                return null; // many programs without a package have none
            }
        }

        private static string? Optional(Func<string?> read)
        {
            try
            {
                return read();
            }
            catch (Exception ex) when (IsWindowsFailure(ex))
            {
                return null; // the app is not installed (any more), or Windows knows nothing about it
            }
        }
    }
}
