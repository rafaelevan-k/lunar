using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Threading;
using Lunar.Application.Abstractions.Settings;
using Lunar.Application.Abstractions.Shell;
using Lunar.Application.Settings;
using Lunar.Application.Settings.Models;
using Lunar.Application.Shell.Models;
using Lunar.Desktop.Controls;
using Lunar.Desktop.Features.Converter;
using Lunar.Desktop.Features.Settings;
using Lunar.Desktop.UITests.Themes;
using Lunar.Domain.Shared;
using Xunit;

namespace Lunar.Desktop.UITests.Features;

// FE-23: the real Settings window on an STA thread, far off screen and never activated, over the real view model and service with fakes for
// the file, the displays and the folder dialog. How it looks to a person on a real desktop, Narrator reading it, 100-200% scaling, a second
// monitor and the real tray click are manual checks (NOT_RUN here).
public sealed partial class SettingsWindowTests
{
    internal sealed class Repository : ISettingsRepository
    {
        public LunarSettings Stored { get; set; } = LunarSettings.Defaults;

        public SettingsRecovery Recovery { get; set; } = SettingsRecovery.None;

        public ErrorCode? FailSaveWith { get; set; }

        public int Saves { get; private set; }

        public Task<Result<SettingsLoadResult>> LoadAsync(CancellationToken cancellationToken) =>
            Task.FromResult(Result.Success(new SettingsLoadResult(Stored, Recovery)));

        public Task<Result> SaveAsync(LunarSettings settings, CancellationToken cancellationToken)
        {
            if (FailSaveWith is { } code)
                return Task.FromResult(Result.Failure(new OperationError(code, "Cannot write.")));
            Stored = settings;
            Saves++;
            return Task.FromResult(Result.Success());
        }
    }

    internal sealed class Environment : IWindowEnvironment
    {
        public event Action? DisplaysChanged
        {
            add { }
            remove { }
        }

        public Result Start() => Result.Success();

        public Result<IReadOnlyList<DisplayInfo>> GetDisplays() => Result.Success<IReadOnlyList<DisplayInfo>>(
        [
            new("\\\\.\\DISPLAY1", true, new PixelRect(0, 0, 1920, 1080), new PixelRect(0, 0, 1920, 1040), 96, 96),
            new("\\\\.\\DISPLAY2", false, new PixelRect(1920, 0, 1280, 720), new PixelRect(1920, 0, 1280, 680), 96, 96)
        ]);

        public void Dispose()
        {
        }
    }

    internal sealed class Folders : IFolderPicker
    {
        public string? PickFolder() => null;
    }

    private static ResourceDictionary Load(params string[] relative)
    {
        var path = System.IO.Path.Combine([ThemeTokenTests.DesktopDirectory, .. relative]);
        var text = File.ReadAllText(path).Replace("\"clr-namespace:Lunar.Desktop.Controls\"", "\"clr-namespace:Lunar.Desktop.Controls;assembly=Lunar.Desktop\"")
            .Replace("\"clr-namespace:Lunar.Desktop.Shell\"", "\"clr-namespace:Lunar.Desktop.Shell;assembly=Lunar.Desktop\"");
        return (ResourceDictionary)XamlReader.Parse(text);
    }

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
            throw new InvalidOperationException("WPF settings window check failed.", failure);
    }

    private static void Pump() => Dispatcher.CurrentDispatcher.Invoke(DispatcherPriority.ContextIdle, new Action(() => { }));

    private static IEnumerable<T> Descendants<T>(DependencyObject root)
        where T : DependencyObject
    {
        var count = VisualTreeHelper.GetChildrenCount(root);
        for (var i = 0; i < count; i++)
        {
            var child = VisualTreeHelper.GetChild(root, i);
            if (child is T match)
                yield return match;
            foreach (var nested in Descendants<T>(child))
                yield return nested;
        }
    }

    private sealed class Rig : IDisposable
    {
        public Repository Repository { get; } = new();

        public SettingsService Service { get; }

        public SettingsViewModel Model { get; private set; } = null!;

        public SettingsWindow Window { get; private set; } = null!;

        public Lunar.Application.Shell.UseCases.OpenIslandShortcut? Shortcut { get; private set; }

        public Rig(Action<Repository>? configure = null, string palette = "Colors.Dark.xaml", double width = 720, double height = 620,
            StartupSwitch? startup = null, Lunar.Desktop.Shell.CaptureExclusionGuard? capture = null, bool openShortcut = false, bool translation = false)
        {
            configure?.Invoke(Repository);
            Service = new SettingsService(Repository);
            Service.LoadAsync(CancellationToken.None).GetAwaiter().GetResult();
            Model = new SettingsViewModel(Service, new Environment(), new Folders(), work => work(), false, null, startup, capture)
            {
                OpenShortcut = openShortcut
                    ? new OpenShortcutViewModel(Service, Shortcut = new Lunar.Application.Shell.UseCases.OpenIslandShortcut(new ScreenTranslationUiTests.FakeShortcut(), Service), work => work())
                    : null,
                Translation = translation
                    ? new Lunar.Desktop.Features.Translate.TranslationSettingsViewModel(Service, new ScreenTranslationUiTests.FakeKeys(), new ScreenTranslationUiTests.FakeTranslator(),
                        new ScreenTranslationUiTests.FakeShortcut(), work => work())
                    : null
            };
            Shortcut?.StartAsync(CancellationToken.None).GetAwaiter().GetResult();
            Window = new SettingsWindow { DataContext = Model };
            Window.Resources.MergedDictionaries.Add(Load("Themes", palette));
            Window.Resources.MergedDictionaries.Add(Load("Themes", "Typography.xaml"));
            Window.Resources.MergedDictionaries.Add(Load("Themes", "Spacing.xaml"));
            Window.Resources.MergedDictionaries.Add(Load("Themes", "Components.xaml"));
            Window.Resources.MergedDictionaries.Add(Load("Controls", "ControlStyles.xaml"));
            Window.WindowStartupLocation = WindowStartupLocation.Manual;
            Window.Left = -20000;
            Window.Top = -20000;
            Window.Width = width;
            Window.Height = height;
            Window.ShowActivated = false;
            Window.ShowInTaskbar = false;
            Window.Show();
            Window.UpdateLayout();
        }

        public T Named<T>(string name)
            where T : class
        {
            var found = (Window.FindName(name) as T) ?? throw new InvalidOperationException(name + " is missing.");
            Window.Reveal((DependencyObject)(object)found); // its category, as a person would choose it first
            Window.UpdateLayout();
            return found;
        }

        /// <summary>Runs the check in each category that is offered.</summary>
        public void InEachCategory(Action<SettingsCategory> check)
        {
            foreach (var category in Enum.GetValues<SettingsCategory>())
            {
                if (((ListBoxItem)Window.Categories.Items[(int)category]).Visibility != Visibility.Visible)
                    continue;
                Window.Select(category);
                Pump();
                Window.UpdateLayout();
                check(category);
            }
        }

        public void Dispose()
        {
            Window.Close();
            Model.OpenShortcut?.Dispose();
            Shortcut?.Dispose();
            Model.Dispose();
            Service.Dispose();
        }
    }

    private static string NameOf(DependencyObject element)
    {
        var name = AutomationProperties.GetName(element);
        if (!string.IsNullOrWhiteSpace(name))
            return name;
        return (element as ContentControl)?.Content as string ?? string.Empty;
    }

    private static bool Shown(UIElement element)
    {
        for (DependencyObject? current = element; current is UIElement ui; current = VisualTreeHelper.GetParent(current))
        {
            if (ui.Visibility != Visibility.Visible)
                return false;
        }

        return true;
    }

    [Fact]
    public void EveryControlThatCanBeUsedHasAnAccessibleName() => RunOnSta(() =>
    {
        using var rig = new Rig();

        var count = 0;
        rig.InEachCategory(_ =>
        {
            var controls = Descendants<ButtonBase>(rig.Window).Where(c => c is not RepeatButton && Shown(c)).ToList();
            count += controls.Count;
            Assert.All(controls, c => Assert.False(string.IsNullOrWhiteSpace(NameOf(c)), $"{c.GetType().Name} has no name."));
        });
        Assert.True(count >= 40, $"Only {count} controls were found.");
    });

    [Fact]
    public void ThereIsNoFreeTextFieldBecauseEverythingIsAChoiceASwitchOrAFolderDialog() => RunOnSta(() =>
    {
        using var rig = new Rig();
        // Two reviewed exceptions: the Translation card needs the user's key region and a shortcut (ADR-0028), and so does opening the island (ADR-0032 §3).
        // Everything else stays a choice.
        var translationCard = rig.Named<Border>("TranslationCard");
        Assert.Equal(["OpenShortcutBox", "TranslationRegion", "TranslationShortcut", "TranslationSignUp"],
            Written<TextBox>(rig.Window).Select(t => t.Name).Order(StringComparer.Ordinal));
        Assert.All(Written<TextBox>(rig.Window).Where(t => t.Name != "OpenShortcutBox"), t => Assert.Contains(t, Written<TextBox>(translationCard)));
        Assert.Equal(["TranslationKeyBox"], Written<PasswordBox>(rig.Window).Select(p => p.Name)); // the key, masked, cleared after saving
        Assert.Empty(Written<ComboBox>(rig.Window));
    });

    // Everything that stands in the page, also what is not shown now.
    private static IEnumerable<T> Written<T>(DependencyObject root)
        where T : DependencyObject
    {
        foreach (var child in LogicalTreeHelper.GetChildren(root).OfType<DependencyObject>())
        {
            if (child is T match)
                yield return match;
            foreach (var inner in Written<T>(child))
                yield return inner;
        }
    }

    [Fact]
    public void TheWindowIsAnOrdinaryActivatingWindowWithATaskbarEntryAndATitle() => RunOnSta(() =>
    {
        var window = new SettingsWindow();

        Assert.Equal("Lunar settings", window.Title);
        Assert.Equal("Lunar settings", AutomationProperties.GetName(window));
        Assert.True(window.ShowInTaskbar);
        Assert.True(window.ShowActivated);
        Assert.NotEqual(WindowStyle.None, window.WindowStyle);
        Assert.False(window.Topmost);
        window.Close();
    });

    [Fact]
    public void EachSwitchDrawsTheSavedStateAndPressingItSavesAndMovesIt() => RunOnSta(() =>
    {
        using var rig = new Rig();
        var reduce = rig.Named<Button>("ReduceMotionSwitch");
        var eyes = rig.Named<Button>("EyesSwitch");
        var diagnostics = rig.Named<Button>("DiagnosticsSwitch");

        Assert.False(SwitchState.GetIsOn(reduce));
        Assert.True(SwitchState.GetIsOn(eyes));
        Assert.False(SwitchState.GetIsOn(diagnostics));

        reduce.Command.Execute(null);
        eyes.Command.Execute(null);
        Pump();

        Assert.True(SwitchState.GetIsOn(reduce));
        Assert.False(SwitchState.GetIsOn(eyes));
        Assert.True(rig.Repository.Stored.Appearance.ReduceMotion);
        Assert.False(rig.Repository.Stored.Appearance.EyeAnimationEnabled);
    });

    // FE-42, ADR-0029: on by default, saved when pressed, and a screen reader hears its name and what it does.
    [Fact]
    public void TheHideWhenDuplicatedSwitchIsOnByDefaultSavesAndIsNamed() => RunOnSta(() =>
    {
        using var rig = new Rig();
        var hide = rig.Named<Button>("HideWhenDuplicatedSwitch");

        Assert.True(SwitchState.GetIsOn(hide));
        Assert.Equal("Hide Lunar while the screen is duplicated", AutomationProperties.GetName(hide));
        Assert.Contains("Duplicate", AutomationProperties.GetHelpText(hide), StringComparison.Ordinal);
        Assert.True(hide.Focusable);
        Assert.True(hide.IsTabStop);

        hide.Command.Execute(null);
        Pump();

        Assert.False(SwitchState.GetIsOn(hide));
        Assert.False(rig.Repository.Stored.Privacy.HideWhenDuplicated);
    });

    // FE-43, ADR-0030: the same for closing on a click somewhere else.
    [Fact]
    public void TheCloseOnOutsideClickSwitchIsOnByDefaultSavesAndIsNamed() => RunOnSta(() =>
    {
        using var rig = new Rig();
        var close = rig.Named<Button>("AutoCollapseSwitch");

        Assert.True(SwitchState.GetIsOn(close));
        Assert.Equal("Close the island when I click somewhere else", AutomationProperties.GetName(close));
        Assert.Contains("stays open while you drag a file", AutomationProperties.GetHelpText(close), StringComparison.Ordinal);
        Assert.True(close.Focusable);
        Assert.True(close.IsTabStop);

        close.Command.Execute(null);
        Pump();

        Assert.False(SwitchState.GetIsOn(close));
        Assert.False(rig.Repository.Stored.Appearance.AutoCollapse);
    });

    // FE-51, ADR-0036: the same for the small card.
    [Fact]
    public void TheActivityCardSwitchIsOnByDefaultSavesAndIsNamed() => RunOnSta(() =>
    {
        using var rig = new Rig();
        var card = rig.Named<Button>("ActivityCardSwitch");

        Assert.True(SwitchState.GetIsOn(card));
        Assert.Equal("Show a small card when I click a running activity", AutomationProperties.GetName(card));
        Assert.True(card.IsTabStop);

        card.Command.Execute(null);
        Pump();

        Assert.False(SwitchState.GetIsOn(card));
        Assert.False(rig.Repository.Stored.Island.ActivityCard);
    });

    // FE-60 to FE-62, ADR-0044 to ADR-0046.
    [Theory]
    [InlineData("MusicColorsSwitch", "Colour the open island like the music", true)]
    [InlineData("NotificationsSwitch", "Show Windows notifications in the island", true)]
    [InlineData("HideBannersSwitch", "Only in Lunar, not in the corner too", true)]
    [InlineData("NotificationContentSwitch", "Show what a notification says", true)]
    [InlineData("LyricsSwitch", "Look up lyrics online", false)]
    public void TheSprint15SwitchesStartRightSaveAndAreNamed(string name, string label, bool on) => RunOnSta(() =>
    {
        using var rig = new Rig();
        var button = rig.Named<Button>(name);
        Assert.Equal(on, SwitchState.GetIsOn(button));
        Assert.Equal(label, AutomationProperties.GetName(button));

        button.Command.Execute(null);
        Pump();

        Assert.Equal(!on, SwitchState.GetIsOn(button));
        var stored = rig.Repository.Stored;
        Assert.Equal(!on, name switch
        {
            "MusicColorsSwitch" => stored.Appearance.MusicColors,
            "NotificationsSwitch" => stored.Notifications.Enabled,
            "HideBannersSwitch" => stored.Notifications.HideBanners,
            "NotificationContentSwitch" => stored.Notifications.ShowContent,
            _ => stored.Media.LyricsAllowed
        });
    });

    [Fact]
    public void WithoutNotificationsTheOtherTwoSwitchesWait() => RunOnSta(() =>
    {
        using var rig = new Rig(r => r.Stored = LunarSettings.Defaults with { Notifications = new NotificationSettings { Enabled = false } });

        Assert.False(rig.Named<Button>("HideBannersSwitch").IsEnabled);
        Assert.False(rig.Named<Button>("NotificationContentSwitch").IsEnabled);
    });

    // FE-56, ADR-0038.
    [Fact]
    public void TheTwoNoticeSwitchesAndTheSecondNeedsTheFirst() => RunOnSta(() =>
    {
        using var rig = new Rig();
        var notices = rig.Named<Button>("NoticesSwitch");
        var levels = rig.Named<Button>("LevelNoticesSwitch");
        Assert.True(SwitchState.GetIsOn(notices));
        Assert.False(SwitchState.GetIsOn(levels));
        levels.Command.Execute(null);
        Pump();
        Assert.True(rig.Repository.Stored.Notices.Levels);
        notices.Command.Execute(null);
        Pump();
        Assert.False(rig.Repository.Stored.Notices.Enabled);
        Assert.False(levels.IsEnabled);
        Assert.True(rig.Repository.Stored.Notices.Levels); // the choice is kept
    });

    // FE-54, ADR-0041.
    [Fact]
    public void ThePagesMoveAndHideFromTheKeyboardAndTheLastOneStays() => RunOnSta(() =>
    {
        using var rig = new Rig();
        rig.Window.Activate();
        Pump(); // becoming active reads the displays again and rebuilds the lists
        var list = rig.Named<ItemsControl>("PageList");

        Assert.Equal(18, Buttons().Count); // up, down and show for six pages
        Assert.All(Buttons(), b => Assert.True(b.IsTabStop));
        Assert.False(Button("Move System up").IsEnabled);
        Assert.False(Button("Move Usage down").IsEnabled);

        Press("Move Media up");
        Assert.Equal("Media,System,Pomodoro,Converter,Notes,Usage", rig.Repository.Stored.Island.Pages);
        Assert.False(Button("Move Media up").IsEnabled);
        if (rig.Window.IsActive)
            Assert.Equal("Move Media down", AutomationProperties.GetName((DependencyObject)Keyboard.FocusedElement)); // the keyboard stays with Media

        foreach (var page in new[] { "Media", "System", "Pomodoro", "File converter", "Notes" })
            Press("Show " + page);
        Assert.Equal("Media,System,Pomodoro,Converter,Notes", rig.Repository.Stored.Island.HiddenPages);
        Assert.False(Button("Show Usage").IsEnabled); // the last one stays
        Assert.True(SwitchState.GetIsOn(Button("Show Usage")));

        List<ButtonBase> Buttons() => Descendants<ButtonBase>(list).ToList();
        ButtonBase Button(string name) => Buttons().Single(b => AutomationProperties.GetName(b) == name);
        void Press(string name)
        {
            var button = Button(name);
            button.Focus();
            button.Command.Execute(null);
            Pump();
        }
    });

    // FE-53, ADR-0043.
    [Fact]
    public void TheEyesChoiceIsWhileClosedByDefaultAndSaves() => RunOnSta(() =>
    {
        using var rig = new Rig();
        var choices = Descendants<RadioButton>(rig.Named<ItemsControl>("EyesList")).ToList();
        Assert.Equal(["While closed", "Always", "Never"], choices.Select(AutomationProperties.GetName));
        Assert.Equal([true, false, false], choices.Select(c => c.IsChecked == true));

        choices[2].Command.Execute(null);
        Pump();

        Assert.Equal(EyesVisibility.Never, rig.Repository.Stored.Appearance.Eyes);
        Assert.True(Descendants<RadioButton>(rig.Named<ItemsControl>("EyesList")).Last().IsChecked);
    });

    // FE-44, ADR-0031: the same for hiding in full-screen apps.
    [Fact]
    public void TheHideInFullscreenSwitchIsOnByDefaultSavesAndIsNamed() => RunOnSta(() =>
    {
        using var rig = new Rig();
        var hide = rig.Named<Button>("HideInFullscreenSwitch");

        Assert.True(SwitchState.GetIsOn(hide));
        Assert.Equal("Hide the island in full-screen apps", AutomationProperties.GetName(hide));
        Assert.Contains("films, games and slide shows", AutomationProperties.GetHelpText(hide), StringComparison.Ordinal);
        Assert.True(hide.Focusable);
        Assert.True(hide.IsTabStop);

        hide.Command.Execute(null);
        Pump();

        Assert.False(SwitchState.GetIsOn(hide));
        Assert.False(rig.Repository.Stored.Island.HideInFullscreen);
    });

    [Fact]
    public void AFailedSaveLeavesTheSwitchWhereItWasAndShowsWhy() => RunOnSta(() =>
    {
        using var rig = new Rig();
        rig.Repository.FailSaveWith = ErrorCode.IoFailure;
        var reduce = rig.Named<Button>("ReduceMotionSwitch");
        Assert.Equal(Visibility.Collapsed, rig.Named<Border>("ProblemCard").Visibility);

        reduce.Command.Execute(null);
        Pump();
        rig.Window.UpdateLayout();

        Assert.False(SwitchState.GetIsOn(reduce));
        Assert.Equal(Visibility.Visible, rig.Named<Border>("ProblemCard").Visibility);
        Assert.Equal(SettingsText.SaveFailed, rig.Named<TextBlock>("ProblemText").Text);
        Assert.Equal(AutomationLiveSetting.Assertive, AutomationProperties.GetLiveSetting(rig.Named<Border>("ProblemCard")));
    });

    [Fact]
    public void WithoutARegistrationStartWithWindowsIsShownSwitchedOffDisabledAndSaysWhy() => RunOnSta(() =>
    {
        using var rig = new Rig();
        var startup = rig.Named<Button>("StartupSwitch");

        Assert.False(startup.IsEnabled);
        Assert.False(SwitchState.GetIsOn(startup));
        Assert.Equal(Lunar.Desktop.Resources.Strings.Get("X.StartWithWindows"), AutomationProperties.GetName(startup));
        Assert.Equal(SettingsText.StartupUnavailable, AutomationProperties.GetHelpText(startup));
        Assert.Equal(SettingsText.StartupUnavailable, rig.Named<SettingRow>("StartupRow").Hint);
    });

    [Fact]
    public void StartWithWindowsSwitchesOnAndOffAndTheRowSaysWhatWindowsWillDo() => RunOnSta(() =>
    {
        var fake = new StartupSwitchTests.FakeRegistration();
        using var rig = new Rig(startup: new StartupSwitch(fake));
        var button = rig.Named<Button>("StartupSwitch");

        Assert.True(button.IsEnabled);
        Assert.False(SwitchState.GetIsOn(button));
        Assert.Equal(SettingsText.Startup(true, false), rig.Named<SettingRow>("StartupRow").Hint);

        button.Command.Execute(null);
        Pump();
        rig.Window.UpdateLayout();

        Assert.True(fake.On);
        Assert.True(SwitchState.GetIsOn(button));
        Assert.Equal(SettingsText.Startup(true, true), rig.Named<SettingRow>("StartupRow").Hint);
        Assert.Equal(SettingsText.Startup(true, true), AutomationProperties.GetHelpText(button));

        button.Command.Execute(null);
        Pump();
        Assert.False(fake.On);
        Assert.False(SwitchState.GetIsOn(button));
    });

    [Fact]
    public void ARefusedStartWithWindowsChangeKeepsTheSwitchAndSaysSo() => RunOnSta(() =>
    {
        var fake = new StartupSwitchTests.FakeRegistration { ChangeFails = ErrorCode.AccessDenied };
        using var rig = new Rig(startup: new StartupSwitch(fake));
        var button = rig.Named<Button>("StartupSwitch");

        button.Command.Execute(null);
        Pump();
        rig.Window.UpdateLayout();

        Assert.False(SwitchState.GetIsOn(button));
        Assert.Equal(Visibility.Visible, rig.Named<Border>("ProblemCard").Visibility);
        Assert.Equal(SettingsText.StartupFailed, rig.Named<TextBlock>("ProblemText").Text);
    });

    [Fact]
    public void BringingTheWindowForwardRereadsStartWithWindowsAndClosingItLetsGoOfTheSwitch() => RunOnSta(() =>
    {
        var fake = new StartupSwitchTests.FakeRegistration { On = true };
        var shared = new StartupSwitch(fake);
        var baseline = Lunar.Desktop.UITests.Lifecycle.EventAudit.HandlerCount(shared, nameof(StartupSwitch.Changed));
        var button = default(Button);
        using (var rig = new Rig(startup: shared))
        {
            button = rig.Named<Button>("StartupSwitch");
            Assert.True(SwitchState.GetIsOn(button));
            Assert.Equal(baseline + 1, Lunar.Desktop.UITests.Lifecycle.EventAudit.HandlerCount(shared, nameof(StartupSwitch.Changed)));

            fake.On = false; // switched off in Task Manager meanwhile
            rig.Model.RefreshDisplays(); // what activating the window does
            Pump();
            Assert.False(SwitchState.GetIsOn(button));
        }

        Assert.Equal(baseline, Lunar.Desktop.UITests.Lifecycle.EventAudit.HandlerCount(shared, nameof(StartupSwitch.Changed)));
    });

    [Fact]
    public void ThemeAndDisplayChoicesAreRadioButtonsThatSayWhichOneIsSelected() => RunOnSta(() =>
    {
        using var rig = new Rig(r => r.Stored = LunarSettings.Defaults with { Appearance = new AppearanceSettings { Theme = ThemePreference.Dark } });

        var themes = Descendants<RadioButton>(rig.Named<ItemsControl>("ThemeList")).ToList();
        var monitors = Descendants<RadioButton>(rig.Named<ItemsControl>("MonitorList")).ToList();

        Assert.Equal(["Match Windows", "Dark", "Light"], themes.Select(NameOf));
        Assert.Equal([false, true, false], themes.Select(t => t.IsChecked == true));
        Assert.Equal(3, monitors.Count); // main display plus two connected
        Assert.Equal([true, false, false], monitors.Select(m => m.IsChecked == true));
        foreach (var radio in themes)
        {
            var selection = (System.Windows.Automation.Provider.ISelectionItemProvider)UIElementAutomationPeer.CreatePeerForElement(radio).GetPattern(PatternInterface.SelectionItem);
            Assert.Equal(radio.IsChecked == true, selection.IsSelected);
        }
    });

    [Fact]
    public void ChoosingAThemeSavesItAndTheWindowShowsTheNewSelection() => RunOnSta(() =>
    {
        using var rig = new Rig();
        var light = Descendants<RadioButton>(rig.Named<ItemsControl>("ThemeList")).Single(r => NameOf(r) == "Light");

        light.Command.Execute(null);
        Pump();
        rig.Window.UpdateLayout();

        Assert.Equal(ThemePreference.Light, rig.Repository.Stored.Appearance.Theme);
        var after = Descendants<RadioButton>(rig.Named<ItemsControl>("ThemeList")).ToList();
        Assert.Equal([false, false, true], after.Select(t => t.IsChecked == true));
    });

    [Fact]
    public void TheOffsetButtonsMoveItInStepsAndTheValueIsShown() => RunOnSta(() =>
    {
        using var rig = new Rig();
        Assert.Equal("8 px", rig.Named<TextBlock>("OffsetValue").Text);

        rig.Named<Button>("OffsetUpButton").Command.Execute(null);
        Pump();

        Assert.Equal("12 px", rig.Named<TextBlock>("OffsetValue").Text);
        Assert.Equal(12, rig.Repository.Stored.Island.TopOffsetDip);
    });

    [Fact]
    public void TheFolderRowShowsTheDefaultOrTheSavedFolderAndTheClearButtonFollows() => RunOnSta(() =>
    {
        using var rig = new Rig();
        Assert.Equal(SettingsText.FolderDefault, rig.Named<TextBlock>("FolderText").Text);
        Assert.False(rig.Named<Button>("ClearFolderButton").IsEnabled);

        using var withFolder = new Rig(r => r.Stored = LunarSettings.Defaults with { Conversion = new ConversionSettings { OutputDirectory = @"D:\Converted" } });
        Assert.Equal(@"D:\Converted", withFolder.Named<TextBlock>("FolderText").Text);
        Assert.True(withFolder.Named<Button>("ClearFolderButton").IsEnabled);
    });

    [Fact]
    public void ResetAsksInTheWindowAndOnlyConfirmingResetsEverything() => RunOnSta(() =>
    {
        using var rig = new Rig(r => r.Stored = LunarSettings.Defaults with { Usage = new UsageSettings { Enabled = true }, Appearance = new AppearanceSettings { ReduceMotion = true } });
        var confirm = rig.Named<StackPanel>("ResetConfirm");
        Assert.Equal(Visibility.Collapsed, confirm.Visibility);

        rig.Named<Button>("AskResetButton").Command.Execute(null);
        rig.Window.UpdateLayout();
        Assert.Equal(Visibility.Visible, confirm.Visibility);
        Assert.Equal(SettingsText.ResetQuestion, Descendants<TextBlock>(confirm).First().Text);
        Assert.True(rig.Repository.Stored.Usage.Enabled);

        rig.Named<Button>("CancelResetButton").Command.Execute(null);
        rig.Window.UpdateLayout();
        Assert.Equal(Visibility.Collapsed, confirm.Visibility);
        Assert.True(rig.Repository.Stored.Usage.Enabled);

        rig.Named<Button>("AskResetButton").Command.Execute(null);
        rig.Named<Button>("ConfirmResetButton").Command.Execute(null);
        Pump();

        Assert.Equal(LunarSettings.Defaults, rig.Repository.Stored);
    });

    [Fact]
    public void ARepairNoticeShowsOnlyWhenSomethingWasRepairedAndCanBeDismissed() => RunOnSta(() =>
    {
        using var quiet = new Rig();
        Assert.Equal(Visibility.Collapsed, quiet.Named<Border>("NoticeCard").Visibility);

        using var repaired = new Rig(r => r.Recovery = SettingsRecovery.RestoredFromBackup);
        var card = repaired.Named<Border>("NoticeCard");
        Assert.Equal(Visibility.Visible, card.Visibility);
        Assert.Contains("last good copy", repaired.Named<TextBlock>("NoticeText").Text, StringComparison.Ordinal);
        Assert.Equal(AutomationLiveSetting.Polite, AutomationProperties.GetLiveSetting(card));

        repaired.Named<Button>("DismissNoticeButton").Command.Execute(null);
        repaired.Window.UpdateLayout();
        Assert.Equal(Visibility.Collapsed, card.Visibility);
    });

    [Fact]
    public void ANewerFileMakesEveryControlUnavailableAndSaysWhy() => RunOnSta(() =>
    {
        using var rig = new Rig(r =>
        {
            r.Recovery = SettingsRecovery.NewerVersionIgnored;
            r.FailSaveWith = ErrorCode.Unsupported;
        });

        Assert.Equal(SettingsText.ReadOnly, rig.Named<TextBlock>("NoticeText").Text);
        foreach (var name in new[] { "ReduceMotionSwitch", "AutoCollapseSwitch", "ActivityCardSwitch", "HideInFullscreenSwitch", "NoticesSwitch", "NotificationsSwitch", "HideBannersSwitch", "NotificationContentSwitch", "MusicColorsSwitch", "LyricsSwitch", "EyesSwitch", "DiagnosticsSwitch", "HideWhenDuplicatedSwitch", "OffsetUpButton", "OffsetDownButton", "ChooseFolderButton", "AskResetButton" })
            Assert.False(rig.Named<Button>(name).IsEnabled, name);
        rig.InEachCategory(_ => Assert.All(Descendants<RadioButton>(rig.Window), r => Assert.False(r.IsEnabled)));
        Assert.True(rig.Window.Categories.IsEnabled); // looking is still possible
    });

    [Fact]
    public void DiagnosticsSaysItAppliesFromTheNextStartOnlyWhileTheSavedChoiceIsNotInUse() => RunOnSta(() =>
    {
        using var rig = new Rig();
        var note = rig.Named<TextBlock>("DiagnosticsRestart");
        Assert.NotEqual(Visibility.Visible, note.Visibility);

        rig.Named<Button>("DiagnosticsSwitch").Command.Execute(null);
        Pump();
        rig.Window.UpdateLayout();

        Assert.Equal(Visibility.Visible, note.Visibility);
        Assert.Equal(SettingsText.DiagnosticsRestart, note.Text);
        Assert.Contains("never contain file names", rig.Named<SettingRow>("DiagnosticsRow").Hint, StringComparison.Ordinal);
    });

    [Fact]
    public void EveryUsableControlIsReachableByTheKeyboard() => RunOnSta(() =>
    {
        using var rig = new Rig();

        rig.InEachCategory(_ => Assert.All(Descendants<ButtonBase>(rig.Window).Where(c => c is not RepeatButton && Shown(c) && c.IsEnabled), c =>
        {
            Assert.True(c.Focusable, NameOf(c));
            Assert.True(c.IsTabStop, NameOf(c));
        }));
    });

    [Fact]
    public void EscapeClosesTheWindow() => RunOnSta(() =>
    {
        using var rig = new Rig();
        var closed = false;
        rig.Window.Closed += (_, _) => closed = true;

        var escape = new KeyEventArgs(Keyboard.PrimaryDevice, PresentationSource.FromVisual(rig.Window)!, 0, Key.Escape) { RoutedEvent = Keyboard.PreviewKeyDownEvent };
        rig.Window.RaiseEvent(escape);

        Assert.True(closed);
        Assert.True(escape.Handled);
    });

    [Theory]
    [InlineData("Colors.Dark.xaml", 720, 620)]
    [InlineData("Colors.Light.xaml", 720, 620)]
    [InlineData("Colors.HighContrast.xaml", 720, 620)]
    [InlineData("Colors.Dark.xaml", 560, 420)]
    public void NothingIsCutOffSidewaysAndTheContentScrollsVertically(string palette, double width, double height) => RunOnSta(() =>
    {
        using var rig = new Rig(palette: palette, width: width, height: height, openShortcut: true, translation: true);
        rig.InEachCategory(category => AssertFits(rig.Window, category));
    });

    [Theory]
    [InlineData("Colors.Dark.xaml")]
    [InlineData("Colors.Light.xaml")]
    [InlineData("Colors.HighContrast.xaml")]
    public void TextIsReadableOnItsBackgroundInEveryPalette(string palette) => RunOnSta(() =>
    {
        using var rig = new Rig(palette: palette);

        var background = ((SolidColorBrush)rig.Window.FindResource("Lunar.Brush.Background")).Color;
        var surface = ((SolidColorBrush)rig.Window.FindResource("Lunar.Brush.Surface")).Color;
        var primary = ((SolidColorBrush)rig.Window.FindResource("Lunar.Brush.TextPrimary")).Color;
        var secondary = ((SolidColorBrush)rig.Window.FindResource("Lunar.Brush.TextSecondary")).Color;

        Assert.True(Contrast(primary, background) >= 4.5, "title text on the window");
        Assert.True(Contrast(primary, surface) >= 4.5, "body text on a card");
        Assert.True(Contrast(secondary, surface) >= 4.5, "hint text on a card");
    });

    [Fact]
    public void TheLauncherOpensOneWindowAndAskingAgainReusesItAndClosingReleasesIt() => RunOnSta(() =>
    {
        var repository = new Repository();
        using var service = new SettingsService(repository);
        using var launcher = new SettingsWindowLauncher(service, new Environment(), new Folders(), work => work(), diagnosticsInUse: false, log: null, interactive: false);
        Assert.False(launcher.IsOpen);

        launcher.Show();
        var first = launcher.Window;
        launcher.Show();

        Assert.True(launcher.IsOpen);
        Assert.NotNull(first);
        Assert.Same(first, launcher.Window);
        Assert.IsType<SettingsViewModel>(first.DataContext);

        first.Close();
        Assert.False(launcher.IsOpen);
        Assert.Null(launcher.Window);

        launcher.Show();
        Assert.NotSame(first, launcher.Window);
        Assert.True(launcher.IsOpen);
    });

    [Fact]
    public void ClosingTheWindowStopsItsViewModelFollowingTheSettings() => RunOnSta(() =>
    {
        var repository = new Repository();
        using var service = new SettingsService(repository);
        using var launcher = new SettingsWindowLauncher(service, new Environment(), new Folders(), work => work(), diagnosticsInUse: false, log: null, interactive: false);
        launcher.Show();
        var model = (SettingsViewModel)launcher.Window!.DataContext;
        var raised = 0;
        model.PropertyChanged += (_, _) => raised++;

        launcher.Window.Close();
        service.UpdateAsync(s => s with { LaunchAtStartup = true }, CancellationToken.None).GetAwaiter().GetResult();

        Assert.Equal(0, raised);
    });

    // ---- FE-30: hidden from screen sharing --------------------------------------------------------------------

    [Fact]
    public void TheScreenSharingLineSaysLunarIsHiddenAndThereIsNoSwitchForIt() => RunOnSta(() =>
    {
        using var guard = new Lunar.Desktop.Shell.CaptureExclusionGuard(new Shell.CaptureExclusionGuardTests.FakeExclusion());
        using var rig = new Rig(capture: guard);

        var line = rig.Named<TextBlock>("ScreenSharingLine");
        Assert.True(Shown(line));
        Assert.Equal("Lunar is hidden from screen sharing, screenshots and recordings. This is always on.", line.Text);
        Assert.False(rig.Model.ScreenSharingRefused);
        Assert.DoesNotContain(Descendants<ButtonBase>(rig.Window), b =>
            // The switches of ADR-0028 (translation), ADR-0029 (Duplicate mode) and ADR-0031 (full-screen apps) are not about capture; nothing turns ADR-0019 off.
            (NameOf(b).Contains("screen", StringComparison.OrdinalIgnoreCase) && !NameOf(b).Contains("translat", StringComparison.OrdinalIgnoreCase)
                && !NameOf(b).Contains("duplicated", StringComparison.OrdinalIgnoreCase) && !NameOf(b).Contains("full-screen", StringComparison.OrdinalIgnoreCase))
            || NameOf(b).Contains("capture", StringComparison.OrdinalIgnoreCase));
    });

    [Fact]
    public void ARefusalIsShownAsAWarningAsSoonAsItHappens() => RunOnSta(() =>
    {
        var exclusion = new Shell.CaptureExclusionGuardTests.FakeExclusion { Refuse = true };
        using var guard = new Lunar.Desktop.Shell.CaptureExclusionGuard(exclusion);
        using var rig = new Rig(capture: guard);
        var line = rig.Named<TextBlock>("ScreenSharingLine");
        var hidden = line.Foreground;

        var other = new Window { ShowActivated = false, ShowInTaskbar = false };
        guard.Attach(other);
        _ = new System.Windows.Interop.WindowInteropHelper(other).EnsureHandle();
        rig.Window.UpdateLayout();

        Assert.True(rig.Model.ScreenSharingRefused);
        Assert.StartsWith("Windows didn't allow Lunar to hide from screen sharing", line.Text, StringComparison.Ordinal);
        Assert.NotEqual(hidden, line.Foreground);
        other.Close();
    });

    [Fact]
    public void WithoutAGuardTheLineIsNotShown() => RunOnSta(() =>
    {
        using var rig = new Rig();

        Assert.False(Shown(rig.Named<TextBlock>("ScreenSharingLine")));
    });

    [Fact]
    public void TheLauncherHidesTheSettingsWindowBeforeItIsShownOncePerWindow() => RunOnSta(() =>
    {
        var exclusion = new Shell.CaptureExclusionGuardTests.FakeExclusion();
        using var guard = new Lunar.Desktop.Shell.CaptureExclusionGuard(exclusion);
        using var service = new SettingsService(new Repository());
        using var launcher = new SettingsWindowLauncher(service, new Environment(), new Folders(), work => work(), diagnosticsInUse: false,
            log: null, interactive: false, capture: guard);

        launcher.Show();
        launcher.Show(); // brings the same window forward
        var first = new System.Windows.Interop.WindowInteropHelper(launcher.Window!).Handle;
        launcher.Window!.Close();
        launcher.Show();
        var second = new System.Windows.Interop.WindowInteropHelper(launcher.Window!).Handle;

        Assert.Equal([first, second], exclusion.Excluded.Select(e => e.Handle));
        Assert.All(exclusion.Excluded, e => Assert.False(e.WasVisible));
        Assert.Equal(guard.IsRefused, ((SettingsViewModel)launcher.Window!.DataContext).ScreenSharingRefused);
        Assert.NotNull(((SettingsViewModel)launcher.Window!.DataContext).ScreenSharingText);
    });

    // FE-25: no subscription survives a closed window, however many times it is opened.
    [Fact]
    public void OpeningAndClosingTheWindowManyTimesLeavesNoSubscriptionBehind() => RunOnSta(() =>
    {
        using var service = new SettingsService(new Repository());
        using var launcher = new SettingsWindowLauncher(service, new Environment(), new Folders(), work => work(), diagnosticsInUse: false, log: null, interactive: false);
        var baseline = Lifecycle.EventAudit.HandlerCount(service, nameof(SettingsService.Changed));

        for (var i = 0; i < 10; i++)
        {
            launcher.Show();
            Assert.Equal(baseline + 1, Lifecycle.EventAudit.HandlerCount(service, nameof(SettingsService.Changed)));
            launcher.Window!.Close();
            Assert.Equal(baseline, Lifecycle.EventAudit.HandlerCount(service, nameof(SettingsService.Changed)));
        }
    });

    [Fact]
    public void AClosedSettingsWindowCanBeCollected() => RunOnSta(() =>
    {
        using var service = new SettingsService(new Repository());
        using var launcher = new SettingsWindowLauncher(service, new Environment(), new Folders(), work => work(), diagnosticsInUse: false, log: null, interactive: false);

        var window = OpenAndClose(launcher);
        for (var attempt = 0; attempt < 20 && window.IsAlive; attempt++)
        {
            Dispatcher.CurrentDispatcher.Invoke(DispatcherPriority.ApplicationIdle, new Action(() => { }));
            GC.Collect(GC.MaxGeneration, GCCollectionMode.Forced, blocking: true);
            GC.WaitForPendingFinalizers();
            Thread.Sleep(20);
        }

        Assert.False(window.IsAlive, "the window is still referenced after it closed");
    });

    // The view model alone (no window): once disposed, nothing in Lunar keeps it. (After a window closes, WPF's own binding tables may
    // hold its DataContext for a while; that is the framework, not Lunar, so the window test above checks the window and this checks the model.)
    [Fact]
    public void ADisposedSettingsViewModelCanBeCollected() => RunOnSta(() =>
    {
        using var service = new SettingsService(new Repository());
        var model = Release(service);
        for (var attempt = 0; attempt < 10 && model.IsAlive; attempt++)
        {
            GC.Collect();
            GC.WaitForPendingFinalizers();
        }

        Assert.False(model.IsAlive, "the disposed view model is still referenced");
    });

    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
    private static WeakReference Release(SettingsService service)
    {
        var model = new SettingsViewModel(service, new Environment(), new Folders(), work => work(), false);
        var weak = new WeakReference(model);
        model.Dispose();
        return weak;
    }

    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
    private static WeakReference OpenAndClose(SettingsWindowLauncher launcher)
    {
        launcher.Show();
        var window = launcher.Window!;
        var reference = new WeakReference(window);
        window.Close();
        return reference;
    }

    [Fact]
    public void DisposingTheLauncherClosesTheOpenWindow() => RunOnSta(() =>
    {
        var repository = new Repository();
        using var service = new SettingsService(repository);
        var launcher = new SettingsWindowLauncher(service, new Environment(), new Folders(), work => work(), diagnosticsInUse: false, log: null, interactive: false);
        launcher.Show();
        var window = launcher.Window!;

        launcher.Dispose();
        launcher.Show(); // after dispose nothing opens

        Assert.False(window.IsVisible);
        Assert.False(launcher.IsOpen);
    });

    // Every control ends inside the part that scrolls, and the list of categories is whole or can be seen to scroll.
    private static void AssertFits(SettingsWindow window, SettingsCategory category)
    {
        var scroll = window.ContentScroll;
        Assert.True(scroll.ExtentWidth <= scroll.ViewportWidth + 0.5, $"{category}: content is {scroll.ExtentWidth} wide in a {scroll.ViewportWidth} viewport.");
        foreach (var element in Descendants<FrameworkElement>(scroll).Where(e => e is TextBlock or Control && Shown(e) && e.ActualWidth > 0 && scroll.IsAncestorOf(e)))
        {
            var right = element.TranslatePoint(new Point(element.ActualWidth, 0), scroll).X;
            Assert.True(right <= scroll.ActualWidth + 0.5, $"{category}: {(element as TextBlock)?.Text ?? element.Name} ends at {right:0} of {scroll.ActualWidth:0}.");
        }

        var last = window.Categories.Items.Cast<ListBoxItem>().Last();
        var list = Descendants<ScrollViewer>(window.Categories).First();
        Assert.True(list.ComputedVerticalScrollBarVisibility == Visibility.Visible
            || last.TranslatePoint(new Point(0, last.ActualHeight), window.Categories).Y <= window.Categories.ActualHeight + 0.5, "the categories are cut off");
    }

    private static double Contrast(Color a, Color b)
    {
        var la = Luminance(a);
        var lb = Luminance(b);
        var (hi, lo) = la > lb ? (la, lb) : (lb, la);
        return (hi + 0.05) / (lo + 0.05);
    }

    private static double Luminance(Color c)
    {
        static double Channel(byte v)
        {
            var s = v / 255d;
            return s <= 0.03928 ? s / 12.92 : Math.Pow((s + 0.055) / 1.055, 2.4);
        }

        return (0.2126 * Channel(c.R)) + (0.7152 * Channel(c.G)) + (0.0722 * Channel(c.B));
    }

    // FE-24: names, tab stops and tab order of the real page, in English and in Indonesian (the longer words must fit and be named too).
    [Theory]
    [InlineData("en")]
    [InlineData("id")]
    public void TheSettingsWindowIsNamedAndReachableByKeyboard(string language) => RunOnSta(() =>
    {
        Lunar.Desktop.Resources.Strings.Use(language);
        try
        {
            using var rig = new Rig(openShortcut: true, translation: true);
            rig.InEachCategory(_ => Lunar.Desktop.UITests.Accessibility.AutomationAudit.AssertAccessible(rig.Window));
        }
        finally
        {
            Lunar.Desktop.Resources.Strings.Use("en");
        }
    });

    // FE-24, ADR-0017: the language is a choice like the theme; it is saved at once and applies at the next start, and the window says so.
    [Fact]
    public void ChoosingALanguageSavesItAndSaysItAppliesAtTheNextStart() => RunOnSta(() =>
    {
        using var rig = new Rig(r => r.Stored = LunarSettings.Defaults with { Locale = "en" });
        var choices = () => Descendants<RadioButton>(rig.Named<ItemsControl>("LanguageList")).ToList();

        Assert.Equal(["Match Windows", "English", "Bahasa Indonesia"], choices().Select(NameOf));
        Assert.Equal([false, true, false], choices().Select(c => c.IsChecked == true));
        Assert.Equal(Visibility.Collapsed, rig.Named<TextBlock>("LanguageRestart").Visibility);

        choices().Single(c => NameOf(c) == "Bahasa Indonesia").Command.Execute(null);
        Pump();
        rig.Window.UpdateLayout();

        Assert.Equal("id", rig.Repository.Stored.Locale);
        Assert.Equal([false, false, true], choices().Select(c => c.IsChecked == true));
        Assert.Equal(Visibility.Visible, rig.Named<TextBlock>("LanguageRestart").Visibility);
    });

    [Fact]
    public void FollowingWindowsSavesNoLanguageAtAll() => RunOnSta(() =>
    {
        using var rig = new Rig(r => r.Stored = LunarSettings.Defaults with { Locale = "id" });

        Descendants<RadioButton>(rig.Named<ItemsControl>("LanguageList")).Single(c => NameOf(c) == "Match Windows").Command.Execute(null);
        Pump();

        Assert.Null(rig.Repository.Stored.Locale);
    });

    // FE-24: Indonesian words are longer; the page must still fit the island (and nothing may be cut off).
    [Fact]
    public void TheSettingsWindowStillFitsItsSmallestSizeInIndonesian() => RunOnSta(() =>
    {
        Lunar.Desktop.Resources.Strings.Use("id");
        try
        {
            foreach (var palette in new[] { "Colors.Dark.xaml", "Colors.Light.xaml", "Colors.HighContrast.xaml" })
            {
                using var rig = new Rig(palette: palette, width: 560, height: 420, openShortcut: true, translation: true);
                rig.InEachCategory(category => AssertFits(rig.Window, category));
            }
        }
        finally
        {
            Lunar.Desktop.Resources.Strings.Use("en");
        }
    });

    // 2026-11-18, the owner: the Settings window in a soft black and white instead of near-black with pure white.
    [Fact]
    public void TheWindowUsesTheSoftPaletteOverTheLunarOne() => RunOnSta(() =>
    {
        using var rig = new Rig();
        Pump();
        Assert.Equal("Dark", rig.Window.SoftPalette);
        var background = ((SolidColorBrush)rig.Window.Background).Color;
        Assert.Equal((Color)ColorConverter.ConvertFromString("#17181C"), background);
        var dir = System.Environment.GetEnvironmentVariable("LUNAR_RENDER_DIR");
        if (!string.IsNullOrEmpty(dir))
        {
            var root = (FrameworkElement)rig.Window.Content;
            var bmp = new System.Windows.Media.Imaging.RenderTargetBitmap((int)root.ActualWidth * 2, (int)root.ActualHeight * 2, 192, 192, PixelFormats.Pbgra32);
            var fill = new System.Windows.Shapes.Rectangle { Width = root.ActualWidth, Height = root.ActualHeight, Fill = rig.Window.Background };
            fill.Measure(new Size(root.ActualWidth, root.ActualHeight));
            fill.Arrange(new Rect(0, 0, root.ActualWidth, root.ActualHeight));
            bmp.Render(fill);
            bmp.Render(root);
            var encoder = new System.Windows.Media.Imaging.PngBitmapEncoder();
            encoder.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(bmp));
            using var file = File.Create(System.IO.Path.Combine(dir, "6-settings-soft.png"));
            encoder.Save(file);
        }
    });

    // FE-66, ADR-0048: one rule for the outline of every control.
    [Fact]
    public void EveryControlHasTheOneFaceAndNoLineOfItsOwn() => RunOnSta(() =>
    {
        using var rig = new Rig(openShortcut: true, translation: true);
        Pump();
        var seen = 0;
        rig.InEachCategory(category =>
        {
            foreach (var control in Descendants<Control>(rig.Window).Where(c => Shown(c) && c.ActualWidth > 0
                && (c is System.Windows.Controls.Primitives.ButtonBase and not System.Windows.Controls.Primitives.RepeatButton or PasswordBox or ListBoxItem || (c is TextBox { Style: not null } box && box.Name != "TranslationSignUp"))))
            {
                seen++;
                var face = Descendants<SoftFace>(control).FirstOrDefault();
                Assert.True(face is not null, $"{category}: {control.GetType().Name} {control.Name} has another face.");
                Assert.False(face.AlwaysLined);
                Assert.Null(control.FocusVisualStyle);
                Assert.All(Descendants<Border>(control), border => Assert.Equal(new Thickness(0), border.BorderThickness));
            }

            foreach (var card in Descendants<Border>(rig.Window.ContentScroll).Where(b => b.TemplatedParent is null && !rig.Window.Preview.IsAncestorOf(b))) // the picture has the island's own line
                Assert.Equal(new Thickness(0), card.BorderThickness);
        });
        Assert.True(seen > 60, seen.ToString(System.Globalization.CultureInfo.InvariantCulture));
    });

    [Fact]
    public void InHighContrastEveryControlKeepsALine() => RunOnSta(() =>
    {
        using var rig = new Rig(openShortcut: true, translation: true);
        Pump();
        rig.Window.Resources[SystemParameters.HighContrastKey] = true;
        rig.InEachCategory(_ => Assert.All(Descendants<SoftFace>(rig.Window).Where(Shown), face => Assert.True(face.AlwaysLined)));
    });

    // FE-67: every setting of the earlier window is in the new one.
    [Fact]
    public void NoSettingWasLostInTheNewLayout() => RunOnSta(() =>
    {
        using var rig = new Rig(openShortcut: true, translation: true);
        string[] names =
        [
            "ActivityCardSwitch", "AskResetButton", "AutoCollapseSwitch", "CancelResetButton", "ChooseFolderButton", "ClearFolderButton", "ConfirmResetButton", "DiagnosticsSwitch",
            "DismissNoticeButton", "EyesSwitch", "ForgetLyricsButton", "HideBannersSwitch", "HideInFullscreenSwitch", "HideWhenDuplicatedSwitch", "IntroductionButton", "LevelNoticesSwitch",
            "LyricsSwitch", "MediaPillSwitch", "MusicColorsSwitch", "NoticesSwitch", "NotificationContentSwitch", "NotificationsSwitch", "OffsetDownButton", "OffsetUpButton", "OpenShortcutSwitch",
            "ReduceMotionSwitch", "StartupSwitch", "TranslationApplyRegion", "TranslationRemoveKey", "TranslationSaveKey", "TranslationSwitch", "TranslationTestKey", "UpdateCancelButton",
            "UpdateInstallButton", "UpdatesSwitch"
        ];
        Assert.All(names, name => Assert.NotNull(BindingOperations.GetBindingExpression(rig.Named<Button>(name), ButtonBase.CommandProperty)));
        Assert.All(new[] { "EyesList", "IslandStyleList", "LanguageList", "MonitorList", "PageList", "ThemeList", "TranslationTargets" }, name => Assert.NotEmpty(rig.Named<ItemsControl>(name).Items));
    });

    // The size of the window at 150 % on a small laptop, in the longer language, and a good deal larger text.
    [Theory]
    [InlineData("en", 800, 700)]
    [InlineData("id", 800, 700)]
    [InlineData("id", 560, 420)]
    public void WordsAreNeverCutOffInsideARow(string language, double width, double height) => RunOnSta(() =>
    {
        try
        {
            Lunar.Desktop.Resources.Strings.Use(language);
            using var rig = new Rig(openShortcut: true, translation: true, width: width, height: height);
            Pump();
            rig.InEachCategory(category =>
            {
                AssertFits(rig.Window, category);
                foreach (var text in Descendants<TextBlock>(rig.Window).Where(t => Shown(t) && t.ActualWidth > 0 && !string.IsNullOrEmpty(t.Text)))
                {
                    var need = new TextBlock { Text = text.Text, FontFamily = text.FontFamily, FontSize = text.FontSize, FontWeight = text.FontWeight, TextWrapping = text.TextWrapping };
                    need.Measure(new Size(text.TextWrapping == TextWrapping.NoWrap ? double.PositiveInfinity : text.ActualWidth + 0.5, double.PositiveInfinity));
                    Assert.True(need.DesiredSize.Width <= text.ActualWidth + 1.5 && need.DesiredSize.Height <= text.ActualHeight + 1.5, $"{category}: \"{text.Text}\" needs {need.DesiredSize}, has {text.ActualWidth:0} x {text.ActualHeight:0}.");
                }
            });
        }
        finally
        {
            Lunar.Desktop.Resources.Strings.Use("en");
        }
    });

    [Fact]
    public void EveryCategoryHasItsOwnColourAndHighContrastHasNone() => RunOnSta(() =>
    {
        using var rig = new Rig(translation: true);
        Pump();
        var brushes = rig.Window.Categories.Items.Cast<ListBoxItem>().Select(i => i.Background).ToList();
        Assert.Equal(Enum.GetValues<SettingsCategory>().Length, brushes.Count);
        Assert.Equal(brushes.Count, brushes.OfType<LinearGradientBrush>().Select(b => b.GradientStops[0].Color).Distinct().Count());
        Assert.DoesNotContain("Category.", File.ReadAllText(System.IO.Path.Combine(Themes.ThemeTokenTests.DesktopDirectory, "Themes", "Colors.HighContrast.xaml")), StringComparison.Ordinal);
    });

    // FE-71: the slider saves while it moves, one save at a time, and ends at the newest value.
    [Fact]
    public void TheTrayHasASwitchACornerAndItsOwnGlass() => RunOnSta(() =>
    {
        using var rig = new Rig();
        rig.Window.Categories.SelectedIndex = (int)SettingsCategory.Tray;
        Pump();
        Assert.False(rig.Service.Current.Tray.Enabled);
        rig.Window.TraySwitch.Command.Execute(null);
        Pump();
        rig.Window.TrayTransparencySlider.Value = 25;
        Pump();
        var corners = ((SettingsViewModel)rig.Window.DataContext).TrayCorners;
        Assert.Equal([true, false], corners.Select(c => c.IsSelected));
        corners[1].Command.Execute(null);
        Pump();
        Assert.Equal(new TraySettings { Enabled = true, Corner = TrayCorner.UpperRight, Transparency = 25 }, rig.Service.Current.Tray);
        Assert.Equal(LunarSettings.Defaults.Dock, rig.Service.Current.Dock); // each has its own
        foreach (var button in new[] { rig.Window.TrayUsageSwitch, rig.Window.TrayBrowsersSwitch, rig.Window.TraySteamSwitch })
            button.Command.Execute(null);
        Pump();
        Assert.Equal((false, true, true), (rig.Service.Current.Tray.Usage, rig.Service.Current.Tray.BrowserDownloads, rig.Service.Current.Tray.SteamDownloads));
        Assert.Equal([false, true], ((SettingsViewModel)rig.Window.DataContext).TrayCorners.Select(c => c.IsSelected));
        Assert.False(rig.Window.TrayUsageCornerList.IsEnabled); // there is no such panel now
        ((SettingsViewModel)rig.Window.DataContext).TrayUsageCorners[1].Command.Execute(null);
        Pump();
        Assert.Equal(TrayCorner.UpperRight, rig.Service.Current.Tray.UsageCorner);
        Assert.Equal([false, true], ((SettingsViewModel)rig.Window.DataContext).TrayUsageCorners.Select(c => c.IsSelected));
    });

    [Fact]
    public void TheIslandCanBeGlassWithItsOwnTransparency() => RunOnSta(() =>
    {
        using var rig = new Rig();
        rig.Window.Categories.SelectedIndex = (int)SettingsCategory.Appearance;
        Pump();
        var model = (SettingsViewModel)rig.Window.DataContext;
        Assert.Equal([true, false], model.IslandSurfaces.Select(s => s.IsSelected)); // black until the user says so
        Assert.False(rig.Window.IslandTransparencySlider.IsEnabled);

        model.IslandSurfaces[1].Command.Execute(null);
        Pump();
        Assert.Equal(IslandSurface.Glass, rig.Service.Current.Appearance.IslandSurface);
        Assert.True(rig.Window.IslandTransparencySlider.IsEnabled);
        rig.Window.IslandTransparencySlider.Value = 85;
        Pump();
        Assert.Equal(85, rig.Service.Current.Appearance.IslandTransparency);
        Assert.Equal((LunarSettings.Defaults.Dock, LunarSettings.Defaults.Tray), (rig.Service.Current.Dock, rig.Service.Current.Tray)); // each has its own
        Assert.False(model.IslandGlassIsSolid);
    });

    [Fact]
    public void TheGlassOfTheDockIsSavedWhileTheSliderMoves() => RunOnSta(() =>
    {
        using var rig = new Rig();
        rig.Window.Categories.SelectedIndex = (int)SettingsCategory.Dock;
        Pump();
        Assert.Equal(rig.Service.Current.Dock.Transparency, rig.Window.DockTransparencySlider.Value);
        foreach (var value in new[] { 10.0, 35, 80 })
            rig.Window.DockTransparencySlider.Value = value;
        Pump();
        Assert.Equal(80, rig.Service.Current.Dock.Transparency);

        Assert.False(rig.Service.Current.Dock.Enabled);
        rig.Window.DockSwitch.Command.Execute(null);
        Pump();
        Assert.True(rig.Service.Current.Dock.Enabled);
        Assert.Equal(80, rig.Window.DockTransparencySlider.Value);
    });

    [Fact]
    public void TheIslandCanBeSwitchedOffAndOnlyWhatItUsesRests() => RunOnSta(() => // FE-79
    {
        using var rig = new Rig();
        Assert.True(rig.Service.Current.Island.Enabled);
        rig.Window.IslandSwitch.Command.Execute(null);
        Pump();
        Assert.False(rig.Service.Current.Island.Enabled);
        Assert.False(rig.Window.IslandBehaviour.IsEnabled || rig.Window.PageList.IsEnabled);
        Assert.False(rig.Window.OffsetUpButton.Command.CanExecute(null) || rig.Window.OffsetDownButton.Command.CanExecute(null));
        Assert.True(rig.Window.MonitorList.IsEnabled); // the display is the dock's and the tray's too
        Assert.True(rig.Window.IslandSwitch.Command.CanExecute(null));

        rig.Window.IslandSwitch.Command.Execute(null);
        Pump();
        Assert.True(rig.Service.Current.Island.Enabled && rig.Window.IslandBehaviour.IsEnabled && rig.Window.PageList.IsEnabled);
        Assert.True(rig.Window.OffsetUpButton.Command.CanExecute(null));
    });

    [Fact]
    public void TheTitleBarGetsTheColourOfTheWindow() => RunOnSta(() =>
    {
        var frame = new FakeFrame();
        using var rig = new Rig();
        rig.Window.Frame = frame;
        rig.Window.ApplySoftPalette();
        var painted = Assert.Single(frame.Painted);
        Assert.Equal((new System.Windows.Interop.WindowInteropHelper(rig.Window).Handle, true, 0x17181C), painted);
    });

    // Found in the running app: a screen reader selects a choice without a click.
    [Fact]
    public void AChoiceSelectedByAScreenReaderIsSavedOnce() => RunOnSta(() =>
    {
        using var rig = new Rig();
        var before = rig.Repository.Saves;
        var dark = Descendants<RadioButton>(rig.Named<ItemsControl>("ThemeList")).Single(r => NameOf(r) == "Dark");
        var peer = System.Windows.Automation.Peers.UIElementAutomationPeer.CreatePeerForElement(dark);
        ((System.Windows.Automation.Provider.ISelectionItemProvider)peer.GetPattern(System.Windows.Automation.Peers.PatternInterface.SelectionItem)).Select();
        Pump();
        Assert.Equal(ThemePreference.Dark, rig.Repository.Stored.Appearance.Theme);
        Assert.Equal(before + 1, rig.Repository.Saves);
        Assert.Equal("Dark", NameOf(Descendants<RadioButton>(rig.Named<ItemsControl>("ThemeList")).Single(r => r.IsChecked == true)));
    });

    /// <summary>Opt-in, because it needs a desktop that shows the window: the title bar as it is on the screen.</summary>
    [Theory]
    [InlineData(ThemePreference.Dark, 0x17181C)]
    public void OnTheScreenTheTitleBarHasThatColour(ThemePreference theme, int rgb)
    {
        var dir = System.Environment.GetEnvironmentVariable("LUNAR_RENDER_DIR");
        if (string.IsNullOrEmpty(dir))
            Assert.Skip("Looks at a window on the screen; set LUNAR_RENDER_DIR to a folder to run it.");
        RunOnSta(() =>
        {
            using var rig = new Rig(r => r.Stored = r.Stored with { Appearance = r.Stored.Appearance with { Theme = theme } }, width: 800, height: 700);
            rig.Window.Frame = new Lunar.Windows.Shell.WindowsWindowFrame();
            rig.Window.Topmost = true;
            rig.Window.Left = rig.Window.Top = 60;
            rig.Window.ApplySoftPalette();
            var until = DateTime.UtcNow.AddSeconds(1);
            PumpUntil(() => DateTime.UtcNow > until);
            var scale = VisualTreeHelper.GetDpi(rig.Window).DpiScaleX;
            using var copy = new System.Drawing.Bitmap((int)(820 * scale), (int)(720 * scale));
            using (var draw = System.Drawing.Graphics.FromImage(copy))
                draw.CopyFromScreen((int)(50 * scale), (int)(50 * scale), 0, 0, copy.Size);
            copy.Save(System.IO.Path.Combine(dir, $"screen-{theme}.png"));
            Assert.Equal(rgb, copy.GetPixel((int)(400 * scale), (int)(20 * scale)).ToArgb() & 0xFFFFFF);
        });
    }

    private sealed class FakeFrame : Lunar.Application.Abstractions.Shell.IWindowFrame
    {
        public List<(nint Window, bool Dark, int? Color)> Painted { get; } = [];

        public void Paint(nint windowHandle, bool dark, int? color) => Painted.Add((windowHandle, dark, color));
    }

    // FE-68: short movement that nothing waits for, and none with reduced motion.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void TheMarkGlidesToTheChosenItemUnlessMotionIsReduced(bool reduced) => RunOnSta(() =>
    {
        using var rig = new Rig(r => r.Stored = r.Stored with { Appearance = r.Stored.Appearance with { ReduceMotion = reduced } });
        Pump();
        rig.Window.Select(SettingsCategory.Appearance);
        Pump();
        var list = rig.Named<ItemsControl>("ThemeList");
        var mark = Descendants<SelectionGlide>(list).Single();
        Assert.False(mark.IsGliding); // on first sight it is simply there
        AssertAt(mark, mark.Mark, "Match Windows");

        Descendants<RadioButton>(list).Single(r => NameOf(r) == "Light").Command.Execute(null);
        Assert.Equal(ThemePreference.Light, rig.Repository.Stored.Appearance.Theme); // saved before anything has moved
        PumpUntil(() => mark.Target.X > 50);
        AssertAt(mark, mark.Target, "Light");
        Assert.Equal(!reduced && SystemParameters.ClientAreaAnimation, mark.IsGliding); // a Windows without animations has none either
        PumpUntil(() => !mark.IsGliding);
        AssertAt(mark, mark.Mark, "Light");

        void AssertAt(SelectionGlide glide, Rect where, string name)
        {
            var choice = Descendants<RadioButton>(list).Single(r => NameOf(r) == name);
            var at = choice.TransformToVisual(glide).TransformBounds(new Rect(choice.RenderSize));
            Assert.True(Math.Abs(at.X - where.X) < 0.5 && Math.Abs(at.Width - where.Width) < 0.5, $"{name} is at {at}, the mark at {where}.");
        }
    });

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void APageCanBeUsedWhileItComesIn(bool reduced) => RunOnSta(() =>
    {
        using var rig = new Rig(r => r.Stored = r.Stored with { Appearance = r.Stored.Appearance with { ReduceMotion = reduced } });
        Pump();
        rig.Window.Select(SettingsCategory.Privacy);
        var page = rig.Window.PrivacyPage;
        rig.Window.UpdateLayout();
        var button = (Button)rig.Window.FindName("DiagnosticsSwitch");
        Assert.True(button is { IsVisible: true, IsEnabled: true, IsHitTestVisible: true });
        button.Command.Execute(null);
        Assert.True(rig.Repository.Stored.Privacy.DiagnosticsEnabled);
        Assert.Equal(!reduced && SystemParameters.ClientAreaAnimation, Moves(() => page.Opacity, 1));
        Assert.Equal(0, (page.RenderTransform as TranslateTransform)?.Y ?? 0);
    });

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ASwitchSlidesAfterItWasSavedUnlessMotionIsReduced(bool reduced) => RunOnSta(() =>
    {
        using var rig = new Rig(r => r.Stored = r.Stored with { Appearance = r.Stored.Appearance with { ReduceMotion = reduced } });
        Pump();
        var button = rig.Named<Button>("EyesSwitch");
        Pump();
        var face = Descendants<SoftFace>(button).Single();
        Assert.Equal(1, face.OnAmount);
        button.Command.Execute(null);
        Assert.False(rig.Repository.Stored.Appearance.EyeAnimationEnabled);
        Assert.Equal(!reduced && SystemParameters.ClientAreaAnimation, Moves(() => face.OnAmount, 0));
    });

    /// <summary>The value was on its way to where it ends within a second, and is there at the end.</summary>
    private static bool Moves(Func<double> value, double end)
    {
        var moved = false;
        var until = DateTime.UtcNow.AddSeconds(1);
        PumpUntil(() =>
        {
            moved |= value() > Math.Min(end, 1 - end) && value() < 1;
            return DateTime.UtcNow > until;
        });
        Assert.Equal(end, value());
        return moved;
    }

    private static void PumpUntil(Func<bool> done)
    {
        var end = DateTime.UtcNow.AddSeconds(5);
        while (!done() && DateTime.UtcNow < end)
        {
            Pump();
            Thread.Sleep(5);
        }

        Assert.True(done());
    }

    /// <summary>Opt-in: the times between frames while Settings moves, against the pass mark of the island (ADR-0034).</summary>
    [Fact]
    public void MeasuresTheMovementOfSettings()
    {
        var dir = System.Environment.GetEnvironmentVariable("LUNAR_MEASURE_DIR");
        if (string.IsNullOrEmpty(dir))
            Assert.Skip("Measures frame times for a minute; set LUNAR_MEASURE_DIR to a folder to run it.");
        RunOnSta(() =>
        {
            using var file = new StreamWriter(System.IO.Path.Combine(dir, "settings.csv"));
            file.WriteLine("movement;frames;p95Ms;maxMs;within20Percent;over50;verdict");
            using var rig = new Rig(openShortcut: true, translation: true, width: 800, height: 700);
            rig.Window.Left = rig.Window.Top = 40; // on the screen, where frames are really made
            Pump();
            for (var i = 0; i < 8; i++)
                Frames(() => rig.Window.Select((SettingsCategory)i)); // once, unmeasured
            List<double> pages = [], switches = [], choices = [];
            for (var round = 0; round < 6; round++)
            {
                for (var i = 0; i < 8; i++)
                    pages.AddRange(Frames(() => rig.Window.Select((SettingsCategory)i)));
            }

            rig.Window.Select(SettingsCategory.Appearance);
            Frames(() => { });
            for (var i = 0; i < 40; i++)
            {
                switches.AddRange(Frames(() => ((Button)rig.Window.FindName("EyesSwitch")).Command.Execute(null)));
                var list = (ItemsControl)rig.Window.FindName("EyesList");
                choices.AddRange(Frames(() => Descendants<RadioButton>(list).ElementAt((i + 1) % 3).Command.Execute(null)));
            }

            foreach (var (name, frames) in new[] { ("category", pages), ("switch", switches), ("choice", choices) })
            {
                var sorted = frames.Order().ToList();
                var within = 100.0 * sorted.Count(f => f <= 20) / sorted.Count;
                var over = sorted.Count(f => f > 50);
                file.WriteLine(string.Create(System.Globalization.CultureInfo.InvariantCulture,
                    $"{name};{sorted.Count};{sorted[(int)(0.95 * sorted.Count)]:0.0};{sorted[^1]:0.0};{within:0.0};{over};{(within >= 95 && over == 0 ? "PASS" : "FAIL")}"));
            }
        });

        // The frames of a quarter of a second after the change, which is longer than any of the movements.
        static List<double> Frames(Action change)
        {
            List<double> frames = [];
            TimeSpan? last = null;
            var loop = new DispatcherFrame();
            var end = DateTime.UtcNow.AddMilliseconds(250);
            void OnFrame(object? sender, EventArgs e)
            {
                var now = ((RenderingEventArgs)e).RenderingTime;
                if (now == last)
                    return;
                if (last is { } before)
                    frames.Add((now - before).TotalMilliseconds);
                last = now;
                loop.Continue = DateTime.UtcNow < end;
            }

            change();
            CompositionTarget.Rendering += OnFrame;
            Dispatcher.PushFrame(loop);
            CompositionTarget.Rendering -= OnFrame;
            return frames;
        }
    }

    // FE-45, ADR-0032 §3.
    [Fact]
    public void TheRowOfTheOpenShortcutShowsItsKeysAndThatTheyWork() => RunOnSta(() =>
    {
        using (var without = new Rig())
            Assert.False(Shown(without.Named<StackPanel>("OpenShortcutRow")));

        using var rig = new Rig(openShortcut: true);
        Pump();
        var box = rig.Named<ShortcutBox>("OpenShortcutBox");
        Assert.True(Shown(rig.Named<StackPanel>("OpenShortcutRow")));
        Assert.Equal("Ctrl+Alt+L", box.Text);
        Assert.Equal("Shortcut that opens the island", NameOf(box));
        Assert.Contains("opens and closes the island", rig.Named<TextBlock>("OpenShortcutMessage").Text, StringComparison.Ordinal);
        Assert.Contains("Esc keeps the old ones", AutomationProperties.GetHelpText(box), StringComparison.Ordinal);

        var dir = System.Environment.GetEnvironmentVariable("LUNAR_RENDER_DIR");
        if (!string.IsNullOrEmpty(dir))
        {
            var row = rig.Named<StackPanel>("OpenShortcutRow");
            var visual = new DrawingVisual();
            using (var draw = visual.RenderOpen())
            {
                draw.DrawRectangle(rig.Window.Background, null, new Rect(0, 0, row.ActualWidth, row.ActualHeight));
                draw.DrawRectangle(new VisualBrush(row), null, new Rect(0, 0, row.ActualWidth, row.ActualHeight));
            }

            var bmp = new System.Windows.Media.Imaging.RenderTargetBitmap((int)row.ActualWidth * 2, (int)row.ActualHeight * 2, 192, 192, PixelFormats.Pbgra32);
            bmp.Render(visual);
            var encoder = new System.Windows.Media.Imaging.PngBitmapEncoder();
            encoder.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(bmp));
            using var file = File.Create(System.IO.Path.Combine(dir, "settings-open-shortcut.png"));
            encoder.Save(file);
        }

        rig.Service.UpdateAsync(s => s with { Island = s.Island with { OpenShortcutEnabled = false } }, CancellationToken.None).GetAwaiter().GetResult();
        Pump();
        Assert.False(box.IsEnabled);
    });

    // ---- FE-57, ADR-0040 ------------------------------------------------------------------------------------------------

    private static KeyEventArgs Send(UIElement target, Key key)
    {
        var args = new KeyEventArgs(Keyboard.PrimaryDevice, PresentationSource.FromVisual(target)!, 0, key) { RoutedEvent = Keyboard.PreviewKeyDownEvent };
        target.RaiseEvent(args);
        return args;
    }

    [Fact]
    public void OneCategoryIsShownAtATimeAndTranslationOnlyWhenItIsThere() => RunOnSta(() =>
    {
        using var rig = new Rig();
        Assert.Equal("General", rig.Window.CategoryTitle.Text);
        Assert.Equal("Settings", AutomationProperties.GetName(rig.Window.Categories));
        var seen = new List<string>();
        var pages = new FrameworkElement[] { rig.Window.GeneralPage, rig.Window.IslandPage, rig.Window.DockPage, rig.Window.TrayPage, rig.Window.AppearancePage, rig.Window.NoticesPage, rig.Window.ConverterPage, rig.Window.TranslationPage, rig.Window.PrivacyPage, rig.Window.UpdatesPage };
        rig.InEachCategory(category =>
        {
            seen.Add(rig.Window.CategoryTitle.Text);
            Assert.Equal(pages[(int)category], Assert.Single(pages, p => p.IsVisible));
            Assert.Equal(rig.Window.CategoryTitle.Text, AutomationProperties.GetName((ListBoxItem)rig.Window.Categories.SelectedItem));
        });
        Assert.Equal(["General", "Island", "Dock", "Tray", "Appearance", "Notices", "File converter", "Privacy", "Updates"], seen); // this rig has no translation
    });

    [Fact]
    public void TheArrowKeysMoveBetweenTheCategories() => RunOnSta(() =>
    {
        using var rig = new Rig();
        var item = (ListBoxItem)rig.Window.Categories.SelectedItem;
        rig.Window.Activate();
        if (!item.Focus() || !item.IsKeyboardFocused)
            Assert.Skip("This desktop does not give a test window the keyboard.");
        var down = new KeyEventArgs(Keyboard.PrimaryDevice, PresentationSource.FromVisual(item)!, 0, Key.Down) { RoutedEvent = Keyboard.KeyDownEvent };
        item.RaiseEvent(down);
        Assert.Equal("Island", rig.Window.CategoryTitle.Text);
    });

    [Fact]
    public void TheShortcutFieldRecordsKeysKeepsTheOldOnesOnEscAndSaysWhyItRefuses() => RunOnSta(() =>
    {
        using var rig = new Rig(openShortcut: true);
        var box = rig.Named<ShortcutBox>("OpenShortcutBox");
        Assert.True(box.IsReadOnly); // nothing is typed

        box.Start();
        Assert.Equal("Press the keys…", box.Text);
        Assert.True(box.Press(Key.LeftCtrl, ModifierKeys.Control));
        Assert.Equal("Ctrl+…", box.Text);
        Assert.True(box.Press(Key.Escape, ModifierKeys.None));
        Assert.Equal("Ctrl+Alt+L", box.Text);
        Assert.False(box.Press(Key.Tab, ModifierKeys.None)); // on to the next control
        Assert.False(box.Press(Key.F4, ModifierKeys.Alt));
        Assert.False(box.Press(Key.Escape, ModifierKeys.None)); // now it is the window's

        box.Start();
        Assert.True(box.Press(Key.D7, ModifierKeys.Control | ModifierKeys.Shift));
        Pump();
        Assert.Equal("Ctrl+Shift+7", box.Text);
        Assert.Equal("Ctrl+Shift+7", rig.Repository.Stored.Island.OpenShortcut);
        Assert.Contains("Ctrl+Shift+7", rig.Named<TextBlock>("OpenShortcutMessage").Text, StringComparison.Ordinal);

        foreach (var (key, modifiers, words) in new[] { (Key.K, ModifierKeys.None, "with Ctrl, Alt or Win"), (Key.Left, ModifierKeys.Control, "with Ctrl, Alt or Win"), (Key.T, ModifierKeys.Control | ModifierKeys.Alt, "Screen translation already uses") })
        {
            Assert.True(box.Press(key, modifiers));
            Pump();
            Assert.Equal("Ctrl+Shift+7", box.Text); // the old keys stay
            Assert.Equal("Ctrl+Shift+7", rig.Repository.Stored.Island.OpenShortcut);
            Assert.Contains(words, rig.Named<TextBlock>("OpenShortcutMessage").Text, StringComparison.Ordinal);
        }
    });

    // The translation shortcut is the same field.
    [Fact]
    public void TheTranslationShortcutIsRecordedTheSameWay() => RunOnSta(() =>
    {
        using var rig = new Rig(translation: true);
        var box = rig.Named<ShortcutBox>("TranslationShortcut");
        Assert.True(rig.Window.TranslationPage.IsVisible);
        Assert.Equal("Ctrl+Alt+T", box.Text);
        box.Start();
        Assert.True(box.Press(Key.Y, ModifierKeys.Control | ModifierKeys.Alt));
        Pump();
        Assert.Equal("Ctrl+Alt+Y", rig.Repository.Stored.Translate.Shortcut);
        Assert.True(box.Press(Key.L, ModifierKeys.Control | ModifierKeys.Alt)); // opens the island
        Pump();
        Assert.Equal("Ctrl+Alt+Y", box.Text);
        Assert.Equal("Ctrl+Alt+Y", rig.Repository.Stored.Translate.Shortcut);
        Assert.Contains("already opens the island", rig.Named<TextBlock>("TranslationShortcutMessage").Text, StringComparison.Ordinal);
    });

    [Fact]
    public void EscBelongsToTheFieldWhileItRecordsAndThenToTheWindow() => RunOnSta(() =>
    {
        using var rig = new Rig(openShortcut: true);
        var closed = false;
        rig.Window.Closed += (_, _) => closed = true;
        var box = rig.Named<ShortcutBox>("OpenShortcutBox");
        box.Start();
        Assert.True(Send(box, Key.Escape).Handled);
        Assert.False(closed);
        Assert.False(box.IsRecording);
        Send(box, Key.Escape);
        Assert.True(closed);
    });

    [Fact]
    public void TheLauncherOpensTheCategoryThatWasAskedForAndLeavesAnOpenWindowWhereItIs() => RunOnSta(() =>
    {
        using var service = new SettingsService(new Repository());
        using var launcher = new SettingsWindowLauncher(service, new Environment(), new Folders(), work => work(), diagnosticsInUse: false, log: null, interactive: false);
        launcher.Show(SettingsCategory.Privacy);
        Assert.True(launcher.Window!.PrivacyPage.IsVisible);
        launcher.Show();
        Assert.True(launcher.Window.PrivacyPage.IsVisible);
        launcher.Show(SettingsCategory.Updates);
        Assert.True(launcher.Window.UpdatesPage.IsVisible);
    });

    [Fact]
    public void RendersEachCategory()
    {
        var dir = System.Environment.GetEnvironmentVariable("LUNAR_RENDER_DIR");
        if (string.IsNullOrEmpty(dir))
            Assert.Skip("Renders PNGs for a person to look at; set LUNAR_RENDER_DIR to a folder to run it.");
        RunOnSta(() =>
        {
            try
            {
                foreach (var (language, width, height) in new[] { ("en", 720, 620), ("id", 560, 420) })
                {
                    Lunar.Desktop.Resources.Strings.Use(language);
                    using var rig = new Rig(r => r.Stored = r.Stored with { Appearance = r.Stored.Appearance with { ReduceMotion = true } }, openShortcut: true, translation: true, width: width, height: height);
                    Pump();
                    rig.InEachCategory(category => Save(rig.Window, $"settings-{language}-{(int)category}-{category}"));
                    rig.Window.Resources.MergedDictionaries.Add(Load("Themes", "Colors.Settings.Light.xaml"));
                    rig.InEachCategory(category => Save(rig.Window, $"light-{language}-{(int)category}-{category}"));
                }
            }
            finally
            {
                Lunar.Desktop.Resources.Strings.Use("en");
            }
        });

        void Save(Window window, string name)
        {
            var root = (FrameworkElement)window.Content;
            var visual = new DrawingVisual();
            using (var draw = visual.RenderOpen())
            {
                draw.DrawRectangle(window.Background, null, new Rect(0, 0, root.ActualWidth, root.ActualHeight));
                draw.DrawRectangle(new VisualBrush(root) { Stretch = Stretch.None, AlignmentX = AlignmentX.Left, AlignmentY = AlignmentY.Top, ViewboxUnits = BrushMappingMode.Absolute, Viewbox = new Rect(0, 0, root.ActualWidth, root.ActualHeight) }, null, new Rect(0, 0, root.ActualWidth, root.ActualHeight));
            }

            var bmp = new System.Windows.Media.Imaging.RenderTargetBitmap((int)(root.ActualWidth * 1.5), (int)(root.ActualHeight * 1.5), 144, 144, PixelFormats.Pbgra32);
            bmp.Render(visual);
            var encoder = new System.Windows.Media.Imaging.PngBitmapEncoder();
            encoder.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(bmp));
            using var file = File.Create(System.IO.Path.Combine(dir, name + ".png"));
            encoder.Save(file);
        }
    }
}
