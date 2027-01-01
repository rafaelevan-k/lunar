using System.Windows.Controls;
using Lunar.Application.Abstractions.System;
using Lunar.Application.Notices;
using Lunar.Application.Settings.Models;
using Lunar.Application.System.Models;
using Lunar.Desktop.Features.Converter;
using Lunar.Desktop.Navigation;
using Lunar.Desktop.Resources;
using Lunar.Desktop.Shell;
using Lunar.Domain.Shared;
using Xunit;
using static Lunar.Desktop.UITests.Shell.IslandLookTests;

namespace Lunar.Desktop.UITests.Shell;

// FE-56 (ADR-0038): short notices in the closed island.
public sealed class IslandNoticesTests
{
    private sealed class Power : IPowerSource
    {
        public bool Listening { get; private set; }

        public event Action<PowerReading>? Changed;

        public Result Start()
        {
            Listening = true;
            return Result.Success();
        }

        public void Stop() => Listening = false;

        public void Say(bool charger, int percent) => Changed?.Invoke(new PowerReading(charger, percent));

        public void Dispose()
        {
        }
    }

    private sealed class Bluetooth : IBluetoothConnections
    {
        public event Action<string?>? Connected;

        public Result Start() => Result.Success();

        public void Stop()
        {
        }

        public void Say(string? name) => Connected?.Invoke(name);

        public void Dispose()
        {
        }
    }

    private sealed class Setup : IDisposable
    {
        private readonly NoticeMonitor _monitor;

        public Setup(IslandStyle style = IslandStyle.Pill)
        {
            Rig.UseStyle(style);
            _monitor = new NoticeMonitor(Power, Bluetooth, TimeProvider.System);
            Notices = new IslandNotices(Rig.Island, Rig.Activity, Rig.Shell, Rig.Navigation, _monitor, Rig.Conversions, Rig.Volume, Rig.Brightness, Rig.Settings,
                () => Hidden, Timer, Rig.Post);
            Power.Say(false, 50);
        }

        public Rig Rig { get; } = new();

        public Power Power { get; } = new();

        public Bluetooth Bluetooth { get; } = new();

        public Features.MediaPillTests.FakeTimer Timer { get; } = new();

        public IslandNotices Notices { get; }

        public bool Hidden { get; set; }

        public PillMessage? OnScreen
        {
            get
            {
                Rig.Settle();
                return View is { IsVisible: true } view ? view.Message : null;
            }
        }

        public NoticePillView? View => Rig.Shell.Children.OfType<ContentControl>().Select(c => c.Content).OfType<NoticePillView>().FirstOrDefault();

        public void Set(Func<NoticeSettings, NoticeSettings> change)
        {
            Wait(Rig.Settings.UpdateAsync(s => s with { Notices = change(s.Notices) }, CancellationToken.None));
            Rig.Settle();
        }

        public void Dispose()
        {
            Notices.Dispose();
            _monitor.Dispose();
            Rig.Dispose();
        }
    }

    [Theory]
    [InlineData(IslandStyle.Pill)]
    [InlineData(IslandStyle.Notch)]
    public void ANoticeTakesTheIslandsPlaceAndGivesItBack(IslandStyle style) => RunOnSta(() =>
    {
        using var setup = new Setup(style);
        setup.Rig.RunFocus(true);
        var width = setup.Rig.Island.IdleWidth;

        setup.Power.Say(true, 51);
        Assert.Equal(("Plugged in", "51%"), (setup.OnScreen?.Words, setup.OnScreen?.Detail));
        Assert.Equal("Plugged in, 51%", System.Windows.Automation.AutomationProperties.GetName(setup.View!));
        Assert.Equal(IslandNotices.ShownFor, setup.Timer.Pending);
        Assert.True(setup.Rig.Island.IdleWidth > width);
        Assert.Equal(IslandActivity.FocusCountdown, setup.Rig.Activity.Current); // it goes on

        setup.Bluetooth.Say("Buds"); // a newer one replaces it
        Assert.Equal("Buds", setup.OnScreen?.Words);

        setup.Timer.Fire();
        Assert.Null(setup.OnScreen);
        Assert.Null(setup.Notices.Shown);
        Assert.Equal(width, setup.Rig.Island.IdleWidth);
    });

    [Fact]
    public void AClickOpensThePageItBelongsTo() => RunOnSta(() =>
    {
        using var setup = new Setup();
        setup.Rig.Navigation.GoTo(IslandPage.Notes);
        setup.Bluetooth.Say("Buds");
        setup.View!.RequestClick();
        Assert.Equal(IslandPage.System, setup.Rig.Navigation.SelectedPage);
        Assert.Null(setup.Notices.Shown);
        Pump(() => setup.Rig.Island.State == IslandVisualState.Expanded);

        setup.Rig.Open(false);
        setup.Notices.Show(new Notice(NoticeKind.ConversionFinished, Count: 3));
        Assert.Equal(("Converted", "3 files"), (setup.OnScreen?.Words, setup.OnScreen?.Detail));
        setup.View!.RequestClick();
        Assert.Equal(IslandPage.Converter, setup.Rig.Navigation.SelectedPage);
    });

    [Fact]
    public void NeverOverAnOpenOrHiddenIslandARecordingOrATranslation() => RunOnSta(() =>
    {
        using var setup = new Setup();
        setup.Rig.Open(true);
        setup.Bluetooth.Say("One");
        Assert.Null(setup.Notices.Shown);
        setup.Rig.Open(false);
        Assert.Null(setup.OnScreen); // dropped, not kept for later

        setup.Hidden = true;
        setup.Bluetooth.Say("Two");
        Assert.Null(setup.Notices.Shown);
        setup.Hidden = false;

        setup.Bluetooth.Say("Three");
        Assert.NotNull(setup.OnScreen);
        setup.Rig.Record(true); // its buttons take the place at once
        Assert.Null(setup.OnScreen);
        Assert.True(setup.Rig.RecordingView.IsVisible);
        setup.Power.Say(false, 20);
        Assert.Null(setup.Notices.Shown);

        setup.Rig.Record(false);
        setup.Power.Say(false, 19); // a low battery waits for the next reading
        Assert.Equal(("Battery low", "19%", true), (setup.OnScreen?.Words, setup.OnScreen?.Detail, setup.OnScreen?.IsWarning));
        setup.Rig.Open(true);
        Assert.Null(setup.Notices.Shown);
    });

    [Fact]
    public void NeverOverARunningTranslation() => RunOnSta(() =>
    {
        SynchronizationContext.SetSynchronizationContext(new System.Windows.Threading.DispatcherSynchronizationContext(System.Windows.Threading.Dispatcher.CurrentDispatcher));
        using var setup = new Setup();
        Wait(setup.Rig.Settings.UpdateAsync(s => s with { Translate = s.Translate with { Consented = true } }, CancellationToken.None));
        var gate = new TaskCompletionSource();
        var translator = new Features.ScreenTranslationUiTests.FakeTranslator { Wait = gate.Task };
        var keys = new Features.ScreenTranslationUiTests.FakeKeys();
        var shortcut = new Features.ScreenTranslationUiTests.FakeShortcut();
        using var service = new Lunar.Application.Translate.ScreenTranslationService(
            new Features.ScreenTranslationUiTests.FakeCapture(), new Features.ScreenTranslationUiTests.FakeReader(), translator, keys, setup.Rig.Settings);
        using var card = new Lunar.Desktop.Features.Translate.TranslationSettingsViewModel(setup.Rig.Settings, keys, translator, shortcut, work => work());
        using var coordinator = new Lunar.Desktop.Features.Translate.TranslateCoordinator(service, shortcut, setup.Rig.Settings, card, setup.Rig.Post, () => { }, () => "en", (_, _) => { });
        setup.Rig.Activity.AttachTranslation(coordinator, new Lunar.Desktop.Features.Translate.TranslatingPillView(coordinator.CancelCommand));

        setup.Bluetooth.Say("One");
        Assert.NotNull(setup.OnScreen);
        var running = coordinator.TriggerAsync();
        for (var i = 0; i < 200 && setup.Rig.Activity.Current != IslandActivity.Translating; i++)
        {
            Thread.Sleep(10);
            setup.Rig.Settle();
        }

        Assert.Equal(IslandActivity.Translating, setup.Rig.Activity.Current);
        Assert.Null(setup.OnScreen); // its Cancel button takes the place at once
        setup.Bluetooth.Say("Two");
        Assert.Null(setup.Notices.Shown);

        coordinator.CancelCommand.Execute(null);
        gate.SetResult();
        for (var i = 0; i < 200 && (!running.IsCompleted || setup.Rig.Activity.Current == IslandActivity.Translating); i++)
        {
            Thread.Sleep(10);
            setup.Rig.Settle();
        }

        setup.Bluetooth.Say("Three");
        Assert.NotNull(setup.OnScreen);
    });

    [Fact]
    public void TheSwitchStopsEverythingAtOnce() => RunOnSta(() =>
    {
        using var setup = new Setup();
        Assert.True(setup.Power.Listening);
        setup.Bluetooth.Say("Buds");
        setup.Set(n => n with { Enabled = false });
        Assert.Null(setup.OnScreen);
        Assert.False(setup.Power.Listening);
        setup.Notices.Show(new Notice(NoticeKind.ConversionFinished, Count: 1));
        Assert.Null(setup.Notices.Shown);

        setup.Set(n => n with { Enabled = true });
        Assert.True(setup.Power.Listening);
    });

    [Fact]
    public void LevelsOnlyWithTheSecondSwitchAndNeverOverAnotherNotice() => RunOnSta(() =>
    {
        using var setup = new Setup();
        var observers = setup.Rig.Volume.ObserverCount;
        Wait(setup.Rig.Volume.SetVolumeAsync(0.6f, CancellationToken.None));
        setup.Rig.Settle();
        Assert.Null(setup.Notices.Shown);

        setup.Set(n => n with { Levels = true });
        Assert.Equal(observers + 1, setup.Rig.Volume.ObserverCount);
        Wait(setup.Rig.Volume.SetVolumeAsync(0.6f, CancellationToken.None)); // no change, no notice
        setup.Rig.Settle();
        Assert.Null(setup.Notices.Shown);
        Wait(setup.Rig.Volume.SetVolumeAsync(0.4f, CancellationToken.None));
        Pump(() => setup.Notices.Shown is not null);
        Assert.Equal((0.4, "40%"), (setup.OnScreen!.Level!.Value, setup.OnScreen.Detail));
        Assert.InRange(setup.View!.LevelWidth, 20, 100);

        Wait(setup.Rig.Volume.SetMuteAsync(true, CancellationToken.None));
        Pump(() => setup.Notices.Shown?.Muted == true);
        Assert.Equal("Muted", setup.OnScreen!.Detail);

        setup.Rig.Brightness.State = new BrightnessState(70, BrightnessSource.BuiltIn, CapabilityStatus.Supported);
        setup.Rig.Brightness.RaiseChanged("DISPLAY1");
        Pump(() => setup.Notices.Shown?.Kind == NoticeKind.Brightness);
        Assert.Equal("Brightness, 70%", setup.OnScreen!.Spoken);

        setup.Bluetooth.Say("Buds");
        Wait(setup.Rig.Volume.SetMuteAsync(false, CancellationToken.None)); // headphones change the volume as well
        setup.Rig.Settle();
        Assert.Equal("Buds", setup.OnScreen?.Words);

        setup.Set(n => n with { Levels = false });
        Assert.Equal(observers, setup.Rig.Volume.ObserverCount);
    });

    [Fact]
    public void AfterExitNothingIsShownOrFollowed() => RunOnSta(() =>
    {
        using var setup = new Setup();
        setup.Bluetooth.Say("Buds");
        setup.Notices.Dispose();
        Assert.Null(setup.OnScreen);
        Assert.False(setup.Power.Listening);
        setup.Notices.Show(new Notice(NoticeKind.ChargerConnected, 3));
        setup.Notices.Dispose();
        Assert.Null(setup.OnScreen);
    });

    public static TheoryData<string> Languages => ["en", "id"];

    private static readonly Notice[] Each =
    [
        new(NoticeKind.ChargerConnected, 100), new(NoticeKind.BatteryLow, 20), new(NoticeKind.BatteryLow, 9), new(NoticeKind.BluetoothConnected, Name: "WH-1000XM4"),
        new(NoticeKind.BluetoothConnected, Name: "Headphones of a person with a long name"), new(NoticeKind.BluetoothConnected), new(NoticeKind.ConversionFinished, Count: 100),
        new(NoticeKind.ConversionFailed, Count: 1), new(NoticeKind.Volume, 35), new(NoticeKind.Volume, 35, Muted: true), new(NoticeKind.Brightness, 80),
        new(NoticeKind.ConversionFailed, Count: 100)
    ];

    /// <summary>Every notice's own words fit in both styles and languages; only a device's name may be cut.</summary>
    [Theory]
    [MemberData(nameof(Languages))]
    public void TheWordsFit(string language) => RunOnSta(() =>
    {
        try
        {
            Strings.Use(language);
            foreach (var style in new[] { IslandStyle.Pill, IslandStyle.Notch })
            {
                using var setup = new Setup(style);
                foreach (var notice in Each.Where(n => n.Name?.Length is null or < 20))
                {
                    setup.Notices.Show(notice);
                    setup.Rig.Rest();
                    foreach (var text in ((Grid)setup.View!.Content).Children.OfType<TextBlock>().Where(t => t.IsVisible))
                    {
                        var shown = text.ActualWidth;
                        var free = new TextBlock { Text = text.Text, Style = text.Style, FontFamily = text.FontFamily, FontSize = text.FontSize, FontWeight = text.FontWeight };
                        free.Measure(new System.Windows.Size(double.PositiveInfinity, double.PositiveInfinity));
                        Assert.True(shown >= free.DesiredSize.Width - 0.5, $"{style} {language}: \"{text.Text}\" has {shown:0} of {free.DesiredSize.Width:0}");
                    }
                }
            }
        }
        finally
        {
            Strings.Use("en");
        }
    });

    [Fact]
    public void RendersTheNotices()
    {
        var dir = Environment.GetEnvironmentVariable("LUNAR_RENDER_DIR");
        if (string.IsNullOrEmpty(dir))
            Assert.Skip("Renders PNGs for a person to look at; set LUNAR_RENDER_DIR to a folder to run it.");
        RunOnSta(() =>
        {
            try
            {
                foreach (var style in new[] { IslandStyle.Pill, IslandStyle.Notch })
                {
                    foreach (var language in new[] { "en", "id" })
                    {
                        Strings.Use(language);
                        using var setup = new Setup(style);
                        for (var i = 0; i < Each.Length; i++)
                        {
                            setup.Notices.Show(Each[i]);
                            setup.Rig.Rest();
                            SecondActivityTests.SavePicture(setup.Rig, dir, $"notice-{style}-{language}-{i:00}");
                            setup.Timer.Fire();
                        }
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
