using System.Diagnostics;
using Lunar.Application.Notifications;
using Lunar.Windows.Notifications;
using Windows.Data.Xml.Dom;
using Windows.UI.Notifications;
using Xunit;

namespace Lunar.Windows.IntegrationTests.Notifications;

// BE-63: the real Windows list. Sending a notification can show a banner, so that runs only when LUNAR_REAL_NOTIFICATIONS is set. The output never holds
// an app, an id or a text of the notifications that are there.
public sealed class WindowsNotificationRealTests
{
    private const string Sender = @"{1AC14E77-02E7-4E5D-B744-2EB1AE5198B7}\WindowsPowerShell\v1.0\powershell.exe";
    private const string Group = "lunartest";

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task ARealNotificationArrivesOnce()
    {
        if (string.IsNullOrEmpty(System.Environment.GetEnvironmentVariable("LUNAR_REAL_NOTIFICATIONS")))
            Assert.Skip("Sends a real notification. Set LUNAR_REAL_NOTIFICATIONS=1 to run it.");
        if (new WinRtNotificationBackend().GetAccess() != NotificationAccess.Allowed)
            Assert.Skip("This Windows does not let programs read notifications.");

        var tag = Guid.NewGuid().ToString("N")[..12];
        var title = "Lunar test " + tag;
        var arrived = new TaskCompletionSource<AppNotification>(TaskCreationOptions.RunContinuationsAsynchronously);
        var count = 0;
        using var feed = new WindowsNotificationFeed();
        feed.Arrived += item =>
        {
            if (item.Title != title)
                return; // someone else's
            Interlocked.Increment(ref count);
            arrived.TrySetResult(item);
        };
        Assert.True(feed.Start().IsSuccess);
        await Task.Delay(TimeSpan.FromSeconds(2), Ct); // the first look

        var xml = new XmlDocument();
        xml.LoadXml($"<toast duration=\"short\"><visual><binding template=\"ToastGeneric\"><text>{title}</text><text>You can ignore this.</text></binding></visual><audio silent=\"true\"/></toast>");
        var clock = Stopwatch.StartNew();
        ToastNotificationManager.CreateToastNotifier(Sender).Show(new ToastNotification(xml) { Tag = tag, Group = Group });
        try
        {
            var item = await arrived.Task.WaitAsync(TimeSpan.FromSeconds(10), Ct);
            TestContext.Current.SendDiagnosticMessage($"Arrived after {clock.ElapsedMilliseconds} ms, icon {item.Icon?.Length ?? 0} bytes");
            Assert.Equal("You can ignore this.", item.Body);
            Assert.Equal(Sender, item.AppId, ignoreCase: true);
            Assert.NotEmpty(item.AppName);

            await Task.Delay(TimeSpan.FromSeconds(2), Ct);
            Assert.Equal(1, Volatile.Read(ref count));
        }
        finally
        {
            ToastNotificationManager.History.Remove(tag, Group, Sender);
        }
    }
}
