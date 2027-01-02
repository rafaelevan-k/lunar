using Lunar.Desktop.Shell;
using Xunit;
using Forms = System.Windows.Forms;

namespace Lunar.Desktop.UITests.Shell;

// Creates the real NotifyIcon and menu on an STA thread but never makes the icon visible, so nothing appears in
// the user's notification area. Click-to-open on the icon itself and keyboard/mouse use of the real tray menu are
// manual checks recorded in the FE-06 evidence.
public sealed class TrayControllerTests
{
    private static void RunOnSta(Action action)
    {
        Exception? failure = null;
        var thread = new Thread(() =>
        {
            try
            {
                action();
            }
            catch (Exception ex)
            {
                failure = ex;
            }
            finally
            {
                StaDispatcher.ShutDownCurrent();
            }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();
        if (failure is not null)
            throw new InvalidOperationException("Tray check failed.", failure);
    }

    [Fact]
    public void MenuListsTheRequiredItemsInOrder() => RunOnSta(() =>
    {
        using var tray = new TrayController(() => { }, () => { }, visible: false);

        var texts = tray.Menu.Items.Cast<Forms.ToolStripItem>().Select(item => item.Text).ToArray();

        Assert.Equal(new[] { "&Open", "&Settings", "Start with &Windows", "", "E&xit" }, texts);
    });

    // FE-42, ADR-0029: the icon says why the island is not on screen, and Open says how to get it back.
    [Fact]
    public void WhileHiddenForADuplicatedScreenTheIconSaysSo() => RunOnSta(() =>
    {
        using var tray = new TrayController(() => { }, () => { }, visible: false);
        Assert.Equal("Lunar", tray.IconText);

        tray.SetHiddenForDuplicate(true);

        Assert.Equal("Lunar is hidden while the screen is duplicated", tray.IconText);
        Assert.True(tray.IconText.Length <= 127);
        Assert.False(string.IsNullOrWhiteSpace(tray.OpenItem.ToolTipText));

        tray.SetHiddenForDuplicate(false);

        Assert.Equal("Lunar", tray.IconText);
        Assert.Null(tray.OpenItem.ToolTipText);

        // ADR-0031: a full-screen app is said too, and Open still works there; duplication is the stronger reason.
        tray.SetHiddenForFullscreen(true);
        Assert.Equal("Lunar is hidden while an app is full screen", tray.IconText);
        Assert.Null(tray.OpenItem.ToolTipText);
        tray.SetHiddenForDuplicate(true);
        Assert.Equal("Lunar is hidden while the screen is duplicated", tray.IconText);
        tray.SetHiddenForDuplicate(false);
        Assert.Equal("Lunar is hidden while an app is full screen", tray.IconText);
        tray.SetHiddenForFullscreen(false);
        Assert.Equal("Lunar", tray.IconText);

        // FE-79: without an island there is nothing to open; Settings and Exit stay.
        tray.SetIslandOff(true);
        Assert.Equal("Lunar: the island is switched off", tray.IconText);
        Assert.False(tray.OpenItem.Available);
        Assert.True(tray.ExitItem.Available && tray.SettingsItem.Available);
        tray.SetIslandOff(false);
        Assert.Equal("Lunar", tray.IconText);
        Assert.True(tray.OpenItem.Available);
    });

    [Fact]
    public void FeaturesThatDoNotExistYetAreDisabledAndExplained() => RunOnSta(() =>
    {
        using var tray = new TrayController(() => { }, () => { }, visible: false);

        Assert.True(tray.OpenItem.Enabled);
        Assert.True(tray.ExitItem.Enabled);
        Assert.False(tray.SettingsItem.Enabled);
        Assert.False(tray.StartupItem.Enabled);
        Assert.False(tray.StartupItem.Checked);
        Assert.False(string.IsNullOrWhiteSpace(tray.SettingsItem.ToolTipText));
        Assert.False(string.IsNullOrWhiteSpace(tray.StartupItem.ToolTipText));
    });

    [Fact]
    public void EveryMenuItemHasAUniqueAccessKey() => RunOnSta(() =>
    {
        using var tray = new TrayController(() => { }, () => { }, visible: false);

        var keys = tray.Menu.Items.OfType<Forms.ToolStripMenuItem>()
            .Select(item => char.ToUpperInvariant(item.Text![item.Text.IndexOf('&') + 1]))
            .ToArray();

        Assert.Equal(4, keys.Length);
        Assert.Equal(keys.Length, keys.Distinct().Count());
    });

    [Fact]
    public void OpenAndExitInvokeTheirCallbacksExactlyOnce() => RunOnSta(() =>
    {
        int opened = 0, exited = 0;
        using var tray = new TrayController(() => opened++, () => exited++, visible: false);

        tray.OpenItem.PerformClick();
        Assert.Equal((1, 0), (opened, exited));

        tray.ExitItem.PerformClick();
        Assert.Equal((1, 1), (opened, exited));

        tray.SettingsItem.PerformClick();
        tray.StartupItem.PerformClick();
        Assert.Equal((1, 1), (opened, exited));
    });

    [Fact]
    public void StartWithWindowsIsCheckedLikeWindowsAndClickingItFlipsIt() => RunOnSta(() =>
    {
        var fake = new Lunar.Desktop.UITests.Features.StartupSwitchTests.FakeRegistration();
        using var tray = new TrayController(() => { }, () => { }, visible: false,
            startup: new Lunar.Desktop.Features.Settings.StartupSwitch(fake));

        Assert.True(tray.StartupItem.Enabled);
        Assert.False(tray.StartupItem.Checked);

        tray.StartupItem.PerformClick();
        Assert.True(fake.On);
        Assert.True(tray.StartupItem.Checked);

        tray.StartupItem.PerformClick();
        Assert.False(fake.On);
        Assert.False(tray.StartupItem.Checked);
    });

    [Fact]
    public void OpeningTheMenuRereadsStartWithWindowsAndARefusedChangeIsExplained() => RunOnSta(() =>
    {
        var fake = new Lunar.Desktop.UITests.Features.StartupSwitchTests.FakeRegistration();
        using var tray = new TrayController(() => { }, () => { }, visible: false,
            startup: new Lunar.Desktop.Features.Settings.StartupSwitch(fake));
        var normalTip = tray.StartupItem.ToolTipText;

        fake.On = true; // turned on elsewhere (the Settings window)
        typeof(Forms.ContextMenuStrip).GetMethod("OnOpening", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!
            .Invoke(tray.Menu, [new System.ComponentModel.CancelEventArgs()]);
        Assert.True(tray.StartupItem.Checked);

        fake.ChangeFails = Lunar.Domain.Shared.ErrorCode.AccessDenied;
        tray.StartupItem.PerformClick();
        Assert.True(tray.StartupItem.Checked);
        Assert.NotEqual(normalTip, tray.StartupItem.ToolTipText);
    });

    [Fact]
    public void SettingsIsEnabledAndOpensTheWindowOnceWhenItHasSomewhereToGo() => RunOnSta(() =>
    {
        var opened = 0;
        using var tray = new TrayController(() => { }, () => { }, visible: false, openSettings: () => opened++);

        Assert.True(tray.SettingsItem.Enabled);
        Assert.False(tray.StartupItem.Enabled); // Start with Windows still waits for the installer (BE-29)

        tray.SettingsItem.PerformClick();

        Assert.Equal(1, opened);
    });

    [Fact]
    public void SettingsStopsCallingAfterDispose() => RunOnSta(() =>
    {
        var opened = 0;
        var tray = new TrayController(() => { }, () => { }, visible: false, openSettings: () => opened++);

        tray.Dispose();
        tray.SettingsItem.PerformClick();

        Assert.Equal(0, opened);
    });

    [Fact]
    public void DisposeIsIdempotentAndStopsCallbacks() => RunOnSta(() =>
    {
        var exited = 0;
        var tray = new TrayController(() => { }, () => exited++, visible: false);

        tray.Dispose();
        tray.Dispose();
        tray.ExitItem.PerformClick();

        Assert.True(tray.IsDisposed);
        Assert.Equal(0, exited);
    });
}
