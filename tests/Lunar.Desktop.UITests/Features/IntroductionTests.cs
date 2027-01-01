using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using Lunar.Application.Abstractions.Settings;
using Lunar.Application.Settings.Models;
using Lunar.Desktop.Controls;
using Lunar.Desktop.Features.Introduction;
using Lunar.Desktop.Features.Settings;
using Lunar.Desktop.Resources;
using Lunar.Desktop.UITests.Accessibility;
using Lunar.Domain.Shared;
using Xunit;

namespace Lunar.Desktop.UITests.Features;

// FE-58, ADR-0039: the real window over the real settings service, far off screen. A real first start, Narrator and High Contrast are manual checks.
public sealed partial class SettingsWindowTests
{
    private sealed class IntroductionRig : IDisposable
    {
        private readonly SettingsWindowLauncher _settingsWindow;

        public Repository Repository { get; } = new();

        public Lunar.Application.Settings.SettingsService Service { get; }

        public IntroductionLauncher Launcher { get; }

        public IntroductionWindow Window => Launcher.Window!;

        public IntroductionViewModel Model => (IntroductionViewModel)Window.DataContext;

        public IntroductionRig(Action<Repository>? configure = null, string? keys = "Ctrl+Alt+L", string palette = "Colors.Dark.xaml", double width = 520, double height = 520)
        {
            configure?.Invoke(Repository);
            Service = new Lunar.Application.Settings.SettingsService(Repository);
            Service.LoadAsync(CancellationToken.None).GetAwaiter().GetResult();
            _settingsWindow = new SettingsWindowLauncher(Service, new Environment(), new Folders(), work => work(), diagnosticsInUse: false, log: null, interactive: false,
                showIntroduction: () => Launcher!.Show());
            Launcher = new IntroductionLauncher(Service, _settingsWindow.NewModel, () => keys, interactive: false);
            Launcher.Show();
            Window.Resources.MergedDictionaries.Insert(0, Load("Themes", palette));
            Window.Resources.MergedDictionaries.Insert(1, Load("Themes", "Typography.xaml"));
            Window.Resources.MergedDictionaries.Insert(2, Load("Themes", "Spacing.xaml"));
            Window.Resources.MergedDictionaries.Insert(3, Load("Themes", "Components.xaml"));
            Window.Resources.MergedDictionaries.Insert(4, Load("Controls", "ControlStyles.xaml"));
            Window.Width = width;
            Window.Height = height;
            Settle();
        }

        public void Settle()
        {
            Pump();
            Window.UpdateLayout();
        }

        public void Next()
        {
            Window.NextButton.Command.Execute(null);
            if (Launcher.Window is not null)
                Settle();
        }

        public IEnumerable<string> Words() => Descendants<TextBlock>(Window).Where(Shown).Select(t => t.Text);

        public void Dispose()
        {
            Launcher.Dispose();
            _settingsWindow.Dispose();
            Service.Dispose();
        }
    }

    [Theory]
    [InlineData(SettingsRecovery.CreatedDefaults, false, true)]
    [InlineData(SettingsRecovery.CreatedDefaults, true, false)]
    [InlineData(SettingsRecovery.None, false, false)] // an update
    [InlineData(SettingsRecovery.ResetToDefaults, false, false)]
    [InlineData(SettingsRecovery.RestoredFromBackup, false, false)]
    [InlineData(SettingsRecovery.NewerVersionIgnored, false, false)]
    public void TheIntroductionOpensByItselfOnlyOnAFirstStart(SettingsRecovery recovery, bool seen, bool opens)
    {
        var settings = LunarSettings.Defaults with { Island = LunarSettings.Defaults.Island with { IntroductionSeen = seen } };

        Assert.Equal(opens, IntroductionLauncher.IsFirstStart(Result.Success(new SettingsLoadResult(settings, recovery))));
    }

    [Fact]
    public void AFileThatCannotBeReadIsNotAFirstStart() =>
        Assert.False(IntroductionLauncher.IsFirstStart(Result.Failure<SettingsLoadResult>(new OperationError(ErrorCode.AccessDenied, "Locked."))));

    [Fact]
    public void ThreeStepsForwardBackAndDone() => RunOnSta(() =>
    {
        using var rig = new IntroductionRig();
        Assert.Contains("Step 1 of 3", rig.Words());
        Assert.Contains("Click anywhere else to close it.", rig.Words());
        Assert.False(Shown(rig.Window.BackButton));

        rig.Next();
        Assert.Contains("Ctrl+Alt+L opens it from any app.", rig.Words());
        Assert.True(Shown(rig.Window.BackButton));
        Assert.False(Shown(rig.Window.ChoicesPanel));

        rig.Window.BackButton.Command.Execute(null);
        rig.Settle();
        Assert.Contains("Step 1 of 3", rig.Words());

        rig.Next();
        rig.Next();
        Assert.Equal("Done", rig.Window.NextButton.Content);
        Assert.True(Shown(rig.Window.ChoicesPanel));
        rig.Next();
        Assert.Null(rig.Launcher.Window);
    });

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    public void SkipIsOnEveryStepAndItIsSeenFromTheMomentItShows(int step) => RunOnSta(() =>
    {
        using var rig = new IntroductionRig();
        Assert.True(rig.Repository.Stored.Island.IntroductionSeen);
        for (var i = 0; i < step; i++)
            rig.Next();

        Assert.True(Shown(rig.Window.SkipButton) && rig.Window.SkipButton.IsEnabled);
        rig.Window.SkipButton.Command.Execute(null);

        Assert.Null(rig.Launcher.Window);
        Assert.False(IntroductionLauncher.IsFirstStart(Result.Success(new SettingsLoadResult(rig.Repository.Stored, SettingsRecovery.CreatedDefaults))));
    });

    [Fact]
    public void TheWordsFollowWhatIsTurnedOff() => RunOnSta(() =>
    {
        using var rig = new IntroductionRig(
            r => r.Stored = r.Stored with { Appearance = r.Stored.Appearance with { AutoCollapse = false, Eyes = EyesVisibility.Never, IslandStyle = IslandStyle.Notch } },
            keys: null);

        Assert.DoesNotContain("Click anywhere else to close it.", rig.Words());
        Assert.False(rig.Model.ShowsEyes);
        Assert.Equal(new Thickness(0), rig.Window.Island.Margin); // hangs from the edge
        rig.Next();
        Assert.Contains(rig.Words(), w => w.Contains("choose a shortcut", StringComparison.Ordinal));
        Assert.DoesNotContain(rig.Words(), w => w.Contains("Ctrl+Alt+L", StringComparison.Ordinal));
    });

    [Fact]
    public void TheChoicesApplyAtOnceAndThePictureFollows() => RunOnSta(() =>
    {
        using var rig = new IntroductionRig();
        rig.Next();
        rig.Next();
        Assert.Null(Record.Exception(() => Choose(rig.Window.StyleList, "Notch")));
        Assert.Equal(IslandStyle.Notch, rig.Repository.Stored.Appearance.IslandStyle);
        Assert.True(rig.Model.IsNotch);

        Choose(rig.Window.EyesList, "Never");
        Assert.Equal(EyesVisibility.Never, rig.Repository.Stored.Appearance.Eyes);
        Assert.False(rig.Model.ShowsEyes);
        Assert.True(rig.Repository.Stored.Island.IntroductionSeen); // the later saves keep it

        void Choose(ItemsControl list, string name)
        {
            Descendants<RadioButton>(list).Single(r => NameOf(r) == name).Command.Execute(null);
            rig.Settle();
            Assert.True(Descendants<RadioButton>(list).Single(r => NameOf(r) == name).IsChecked);
        }
    });

    [Fact]
    public void StartWithWindowsStaysOffUntilItIsTurnedOnAndAFailedSaveIsSaid() => RunOnSta(() =>
    {
        using var rig = new IntroductionRig();
        rig.Next();
        rig.Next();
        Assert.False(SwitchState.GetIsOn(rig.Window.StartupSwitch));

        rig.Repository.FailSaveWith = ErrorCode.AccessDenied;
        Descendants<RadioButton>(rig.Window.StyleList).Last().Command.Execute(null);
        rig.Settle();

        Assert.True(Shown(rig.Window.Problem));
        Assert.Equal(SettingsText.SaveFailed, rig.Window.Problem.Text);
    });

    [Fact]
    public void SettingsOpensItAgainAndNeverTwice() => RunOnSta(() =>
    {
        using var rig = new IntroductionRig();
        var first = rig.Window;
        var again = rig.Model.Settings.ShowIntroductionCommand!;
        again.Execute(null);
        Assert.Same(first, rig.Window);

        first.Close();
        Assert.Null(rig.Launcher.Window);
        again.Execute(null);
        Assert.NotNull(rig.Launcher.Window);
        Assert.NotSame(first, rig.Launcher.Window);
    });

    [Fact]
    public void TheSettingsWindowOffersTheIntroductionUnderGeneral() => RunOnSta(() =>
    {
        var opened = 0;
        var repository = new Repository();
        using var service = new Lunar.Application.Settings.SettingsService(repository);
        using var launcher = new SettingsWindowLauncher(service, new Environment(), new Folders(), work => work(), diagnosticsInUse: false, log: null, interactive: false,
            showIntroduction: () => opened++);
        launcher.Show();
        Pump();

        Assert.True(Shown(launcher.Window!.IntroductionButton));
        launcher.Window.IntroductionButton.Command.Execute(null);

        Assert.Equal(1, opened);
    });

    [Theory]
    [InlineData("en", "Colors.Dark.xaml", 520, 520)]
    [InlineData("id", "Colors.Light.xaml", 420, 400)]
    [InlineData("id", "Colors.HighContrast.xaml", 420, 400)]
    public void EachStepIsNamedReachableAndNotCutOff(string language, string palette, double width, double height) => RunOnSta(() =>
    {
        Strings.Use(language);
        try
        {
            using var rig = new IntroductionRig(palette: palette, width: width, height: height);
            for (var step = 0; step < IntroductionViewModel.Steps; step++)
            {
                AutomationAudit.AssertAccessible(rig.Window);
                var root = (FrameworkElement)rig.Window.Content;
                foreach (var element in Descendants<FrameworkElement>(root).Where(e => e is TextBlock or ButtonBase && Shown(e) && e.ActualWidth > 0))
                {
                    var right = element.TranslatePoint(new Point(element.ActualWidth, 0), root).X;
                    Assert.True(right <= root.ActualWidth + 0.5, $"Step {step + 1}: {(element as TextBlock)?.Text ?? element.Name} ends at {right:0} of {root.ActualWidth:0}.");
                }

                if (step < IntroductionViewModel.Steps - 1)
                    rig.Next();
            }
        }
        finally
        {
            Strings.Use("en");
        }
    });

    [Fact]
    public void RendersTheIntroduction()
    {
        var dir = System.Environment.GetEnvironmentVariable("LUNAR_RENDER_DIR");
        if (string.IsNullOrEmpty(dir))
            Assert.Skip("Renders PNGs for a person to look at; set LUNAR_RENDER_DIR to a folder to run it.");
        RunOnSta(() =>
        {
            try
            {
                foreach (var (language, width, height) in new[] { ("en", 520, 520), ("id", 420, 400) })
                {
                    Strings.Use(language);
                    using var rig = new IntroductionRig(width: width, height: height);
                    for (var step = 0; step < IntroductionViewModel.Steps; step++)
                    {
                        var root = (FrameworkElement)VisualTreeHelper.GetChild(rig.Window, 0);
                        var bounds = new Rect(0, 0, rig.Window.ActualWidth, rig.Window.ActualHeight);
                        var visual = new DrawingVisual();
                        using (var draw = visual.RenderOpen())
                        {
                            draw.DrawRectangle(rig.Window.Background, null, bounds);
                            var area = new Rect(0, 0, root.ActualWidth, root.ActualHeight);
                            draw.DrawRectangle(new VisualBrush(root) { Stretch = Stretch.None, ViewboxUnits = BrushMappingMode.Absolute, Viewbox = area }, null, area);
                        }

                        var bmp = new System.Windows.Media.Imaging.RenderTargetBitmap((int)(bounds.Width * 1.5), (int)(bounds.Height * 1.5), 144, 144, PixelFormats.Pbgra32);
                        bmp.Render(visual);
                        var encoder = new System.Windows.Media.Imaging.PngBitmapEncoder();
                        encoder.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(bmp));
                        using (var file = File.Create(Path.Combine(dir, $"intro-{language}-{step + 1}.png")))
                            encoder.Save(file);
                        if (step < IntroductionViewModel.Steps - 1)
                            rig.Next();
                    }
                }
            }
            finally
            {
                Strings.Use("en");
            }
        });
    }
}
