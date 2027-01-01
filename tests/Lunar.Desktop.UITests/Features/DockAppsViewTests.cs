using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using Lunar.Application.Dock;
using Lunar.Application.Settings.Models;
using Lunar.Desktop.Features.Dock;
using Lunar.Domain.Shared;
using Xunit;
using static Lunar.Desktop.UITests.Shell.IslandLookTests;

namespace Lunar.Desktop.UITests.Features;

/// <summary>FE-72: Start, the pinned and the open apps, what a click does, pinning, too many apps, keyboard and names.</summary>
public sealed class DockAppsViewTests
{
    private static LunarSettings Pinned(params string[] keys) => LunarSettings.Defaults with { Dock = new DockSettings { Pins = string.Join('|', keys) } };

    private static AppWindow Window(long id, string app, bool active = false) => new(id, app, "Title " + id, false, active);

    [Fact]
    public void PinnedAppsComeFirstThenTheOpenOnesEachWithItsMark() => RunOnSta(() =>
    {
        using var rig = new DockRig(settings: Pinned("mail", "web"));
        rig.Start();
        Assert.Equal("< mail web", rig.Row);

        rig.Open(Window(7, "paint", true), Window(3, "web"));
        Assert.Equal("< mail web paint", rig.Row);
        Assert.Equal((false, true, true), (rig.App("mail").IsOpen, rig.App("web").IsOpen, rig.App("paint").IsActive));
        Assert.Equal(["The mail", "The web, open", "The paint, open"], rig.Model.Places.Skip(1).Select(place => AutomationProperties.GetName(rig.Window.ButtonOf(place)!)));
        Assert.Equal("The web", rig.Window.ButtonOf(rig.App("web"))!.ToolTip);

        rig.Open(Window(3, "web"));
        Assert.Equal("< mail web", rig.Row);
    });

    [Fact]
    public void AClickOpensBringsForwardOrMinimises() => RunOnSta(() =>
    {
        using var rig = new DockRig(settings: Pinned("mail", "web", "notes"));
        rig.Start();
        rig.Open(Window(1, "web"), Window(2, "notes", true));
        foreach (var key in new[] { "mail", "web", "notes" })
        {
            var before = rig.Apps.Asked.Count;
            rig.Window.ButtonOf(rig.App(key))!.Command.Execute(null);
            DockRig.Until(() => rig.Apps.Asked.Count > before);
        }

        Assert.Equal(["open mail", "front 1", "minimize 2"], rig.Apps.Asked);
        Assert.False(rig.Model.HasProblem);
    });

    [Fact]
    public void WhyAClickDidNothingIsSaid() => RunOnSta(() =>
    {
        using var rig = new DockRig(settings: Pinned("mail", "web"));
        rig.Start();
        rig.Open(Window(1, "web"));
        rig.Apps.Refuses = ErrorCode.AccessDenied;
        rig.Model.Click(rig.App("web"));
        DockRig.Until(() => rig.Model.HasProblem);
        Assert.Contains("administrator", rig.Model.Problem, StringComparison.Ordinal);

        rig.Apps.Refuses = ErrorCode.IoFailure;
        rig.Model.Click(rig.App("mail"));
        DockRig.Until(() => rig.Model.Problem == "Windows could not open this app.");
    });

    [Fact]
    public void TheMenuPinsAndUnpins() => RunOnSta(() =>
    {
        using var rig = new DockRig(settings: Pinned("mail"));
        rig.Start();
        rig.Open(Window(1, "web"));

        Choose(rig, "web", "Keep in the dock");
        DockRig.Until(() => rig.Settings.Current.Dock.Pins == "mail|web");
        rig.Open();
        Assert.Equal("< mail web", rig.Row);

        Choose(rig, "mail", "Remove from the dock");
        DockRig.Until(() => rig.Settings.Current.Dock.Pins == "web");
        rig.Settle();
        DockRig.Until(() => rig.Row == "< web");
    });

    [Fact]
    public void TooManyAppsStayOnTheDisplayAndCanAllBeReached() => RunOnSta(() =>
    {
        // Not wider than the real display: Windows cuts a wider window.
        var keys = Enumerable.Range(1, 32).Select(i => "app" + i).ToArray();
        using var rig = new DockRig(settings: Pinned(keys));
        rig.Displays.All = [DockRig.Display(DockRig.Main, null, 900 * DockRig.Dpi / 96, 700 * DockRig.Dpi / 96)];
        rig.Start();
        rig.Settle();

        Assert.True(rig.Window.ActualWidth <= 900, $"{rig.Window.ActualWidth}");
        Assert.IsType<MorePlace>(rig.Model.Places[^1]);
        Assert.Equal(32, rig.Model.Places.OfType<AppPlace>().Concat(rig.Model.Hidden).Distinct().Count());
        var button = rig.Window.ButtonOf(rig.Model.Places[^1])!;
        Assert.True(button.TranslatePoint(new Point(button.ActualWidth, 0), rig.Window).X <= rig.Window.ActualWidth);

        button.Command.Execute(null);
        var menu = rig.Window.Menu!;
        Assert.Equal(rig.Model.Hidden.Select(place => place.Name), menu.Items.Cast<MenuItem>().Select(item => item.Header));
        ((MenuItem)menu.Items[^1]!).RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
        DockRig.Until(() => rig.Apps.Asked.Contains("open app32"));
    });

    [Fact]
    public void AnAppThatIsGoneSaysSoAndCanBeTakenOut() => RunOnSta(() =>
    {
        using var rig = new DockRig(settings: Pinned("gone", "plain"));
        rig.Start();
        DockRig.Until(() => rig.App("plain").Name.Length > 0);
        Assert.Equal(("App not found", "?"), (rig.App("gone").Name, rig.App("gone").Initial));
        Assert.Equal("T", rig.App("plain").Initial);
        Choose(rig, "gone", "Remove from the dock");
        DockRig.Until(() => rig.Settings.Current.Dock.Pins == "plain");
    });

    [Fact]
    public void TheShortcutWorksOnlyWhileTheDockIsOnAndNeverTakesKeysLunarUses() => RunOnSta(() =>
    {
        using (var rig = new DockRig())
        {
            rig.Start();
            Assert.Equal("Ctrl+Alt+D", rig.Keys.Current!.ToString());
            rig.Change(s => s with { Dock = s.Dock with { Enabled = false } });
            Assert.Null(rig.Keys.Current);
            DockRig.Until(() => !rig.Apps.Runs);
            Assert.Equal(0, rig.Apps.Listeners);
        }

        using var other = new DockRig(settings: LunarSettings.Defaults with { Translate = LunarSettings.Defaults.Translate with { Shortcut = "Ctrl+Alt+D" } });
        other.Start();
        Assert.Null(other.Keys.Current);
    });

    [Fact]
    public void ByKeyboard() => RunOnSta(() =>
    {
        using var rig = new DockRig(settings: Pinned("mail", "web"));
        rig.Start();
        rig.Keys.Press();
        DockRig.Pump();
        if (!rig.Window.IsActive || Keyboard.FocusedElement is not Button)
            Assert.Skip("This desktop does not give a test window the keyboard.");
        Assert.Same(rig.Window.ButtonOf(rig.App("mail")), Keyboard.FocusedElement);
        Press(rig, Key.Right);
        Assert.Same(rig.Window.ButtonOf(rig.App("web")), Keyboard.FocusedElement);
        Press(rig, Key.Right);
        Assert.Same(rig.Window.ButtonOf(rig.Model.Places[0]), Keyboard.FocusedElement);
        Press(rig, Key.End);
        Assert.Same(rig.Window.ButtonOf(rig.App("web")), Keyboard.FocusedElement);
        Press(rig, Key.Escape);
        Assert.Equal(1, rig.Previous.Returned);
    });

    // FE-76
    [Fact]
    public void SeveralWindowsOfOneAppAreAChoiceByTitle() => RunOnSta(() =>
    {
        using var rig = new DockRig(settings: Pinned("web"));
        rig.Start();
        rig.Open(Window(4, "web", true), Window(9, "web"), new AppWindow(5, "web", string.Empty, true, false));
        DockRig.Until(() => rig.App("web").Name.Length > 0);
        Assert.Equal("The web, 3 windows open", rig.App("web").AccessibleName);
        rig.Window.ButtonOf(rig.App("web"))!.Command.Execute(null);
        var items = rig.Window.Menu!.Items.Cast<MenuItem>().ToList();
        Assert.Equal(["Title 4", "The web", "Title 9"], items.Select(item => item.Header)); // always in the same order; no title: the name of the app
        Assert.Equal("Title 9", AutomationProperties.GetName(items[2]));
        items[2].RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
        DockRig.Until(() => rig.Apps.Asked.Contains("front 9"));
        rig.Window.Menu!.IsOpen = false;
        DockRig.Until(() => rig.Window.Menu is null); // and with it the titles
    });

    [Fact]
    public void TheMenuOpensAnotherWindowAndAsksToClose() => RunOnSta(() =>
    {
        using var rig = new DockRig(settings: Pinned("mail", "web"));
        rig.Start();
        rig.Open(Window(4, "web"), Window(9, "web"));
        Choose(rig, "web", "Open a new window");
        DockRig.Until(() => rig.Apps.Asked.Contains("open web"));
        Choose(rig, "web", "Close all 2 windows");
        DockRig.Until(() => rig.Apps.Asked.Contains("close 4") && rig.Apps.Asked.Contains("close 9"));
        Choose(rig, "mail", "Open");
        DockRig.Until(() => rig.Apps.Asked.Contains("open mail"));

        rig.Window.OpenMenuOf(rig.App("mail"));
        Assert.DoesNotContain(rig.Window.Menu!.Items.Cast<MenuItem>(), item => ((string)item.Header).StartsWith("Close", StringComparison.Ordinal));
        rig.Window.Menu!.IsOpen = false;
        DockRig.Pump();
    });

    internal static void Choose(DockRig rig, string app, string item)
    {
        DockRig.Until(() => rig.App(app).Name.Length > 0);
        rig.Window.OpenMenuOf(rig.App(app));
        var found = rig.Window.Menu!.Items.Cast<MenuItem>().Single(i => (string)i.Header == item);
        found.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
        rig.Window.Menu!.IsOpen = false;
        DockRig.Pump();
    }

    internal static void Press(DockRig rig, Key key)
    {
        var target = (UIElement)Keyboard.FocusedElement;
        var source = PresentationSource.FromVisual(target)!;
        var down = new KeyEventArgs(Keyboard.PrimaryDevice, source, 0, key) { RoutedEvent = Keyboard.PreviewKeyDownEvent };
        target.RaiseEvent(down);
        if (!down.Handled)
            target.RaiseEvent(new KeyEventArgs(Keyboard.PrimaryDevice, source, 0, key) { RoutedEvent = Keyboard.KeyDownEvent });
        DockRig.Pump();
    }
}
