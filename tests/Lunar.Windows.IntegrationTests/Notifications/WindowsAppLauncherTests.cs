using System.ComponentModel;
using Lunar.Application.Abstractions.Diagnostics;
using Lunar.Domain.Shared;
using Lunar.Windows.Notifications;
using Xunit;

namespace Lunar.Windows.IntegrationTests.Notifications;

// BE-63: only an entry of the Applications folder can be opened, and the sound never fails its caller. Nothing is started or played here.
public sealed class WindowsAppLauncherTests
{
    private sealed class FakeLog : IDiagnosticLog
    {
        public List<DiagnosticEvent> Events { get; } = [];

        public void Write(DiagnosticEvent diagnosticEvent) => Events.Add(diagnosticEvent);
    }

    [Theory]
    [InlineData("5319275A.WhatsAppDesktop_cv1g1gvanyjgm!App")]
    [InlineData("MSEdge")]
    [InlineData("com.squirrel.slack.slack")]
    [InlineData(@"{1AC14E77-02E7-4E5D-B744-2EB1AE5198B7}\WindowsPowerShell\v1.0\powershell.exe")]
    [InlineData(@"{7C5A40EF-A0FB-4BFC-874A-C0F2E0B9FA8E}\Some Maker (x86)\App & More\app.exe")]
    public void AnInstalledAppIsOpenedByItsIdAlone(string appId)
    {
        var started = new List<string>();
        Assert.True(new WindowsAppLauncher(started.Add).Open(appId).IsSuccess);
        Assert.Equal(@"shell:AppsFolder\" + appId, Assert.Single(started));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData(" App")]
    [InlineData("App ")]
    [InlineData(@"C:\Windows\System32\cmd.exe")]
    [InlineData(@"\\server\share\app.exe")]
    [InlineData(@"..\app.exe")]
    [InlineData(@"{guid}\..\..\app.exe")]
    [InlineData(@"{guid}\.\app.exe")]
    [InlineData(@"{guid}\\app.exe")]
    [InlineData(@"App\")]
    [InlineData("https://example.com")]
    [InlineData("-switch")]
    [InlineData("App\" /c calc")]
    [InlineData("App /c calc")]
    [InlineData("App\0")]
    [InlineData("App\n")]
    [InlineData("%TEMP%")]
    [InlineData("App,1")]
    public void AnythingElseStartsNothing(string? appId)
    {
        var launcher = new WindowsAppLauncher(_ => Assert.Fail("Nothing may be started."));
        Assert.Equal(ErrorCode.InvalidInput, launcher.Open(appId!).Error!.Code);
    }

    [Fact]
    public void AnIdThatIsTooLongStartsNothing() => Assert.False(WindowsAppLauncher.IsAppId(new string('a', 261)));

    [Fact]
    public void AnAppWindowsCannotOpenIsAnOrdinaryFailureWithoutItsName()
    {
        var log = new FakeLog();
        var launcher = new WindowsAppLauncher(item => throw new Win32Exception(2, item), log);
        Assert.Equal(ErrorCode.IoFailure, launcher.Open("Secret.App").Error!.Code);
        Assert.DoesNotContain("Secret", Assert.Single(log.Events).ToString(), StringComparison.Ordinal);
    }

    [Fact]
    public void TheSoundIsWindowsOwnNotificationSoundWithoutWaitingOrABeep()
    {
        var played = new List<(string Alias, uint Flags)>();
        new WindowsNotificationSound((alias, flags) =>
        {
            played.Add((alias, flags));
            return false;
        }).Play();
        Assert.Equal(("Notification.Default", 0x00210003u), Assert.Single(played));
    }

    [Fact]
    public void ASoundThatFailsIsOnlyLogged()
    {
        var log = new FakeLog();
        new WindowsNotificationSound((_, _) => throw new DllNotFoundException(), log).Play();
        Assert.Equal("notifications.sound.failed", Assert.Single(log.Events).EventId);
    }
}
