using System.Reflection;
using System.Runtime.CompilerServices;
using System.Windows;
using System.Windows.Threading;
using Lunar.Application.Abstractions.Diagnostics;
using Lunar.Application.Abstractions.Settings;
using Lunar.Application.Abstractions.Shell;
using Lunar.Application.Abstractions.System;
using Lunar.Application.Settings;
using Lunar.Application.Settings.Models;
using Lunar.Desktop.Composition;
using Lunar.Desktop.Features.Translate;
using Lunar.Desktop.Glass;
using Lunar.Desktop.Shell;
using Lunar.Desktop.UITests.Features;
using Microsoft.Extensions.DependencyInjection;
using Xunit;
using static Lunar.Desktop.UITests.Shell.IslandLookTests;

namespace Lunar.Desktop.UITests.Composition;

/// <summary>FE-79: the real island with the real services of this PC. Only when asked for with LUNAR_REAL_ISLAND=1: it shows the island for a moment.</summary>
public sealed class IslandPartTests(ITestOutputHelper output)
{
    [Fact]
    public void SwitchedOffNothingOfTheIslandIsLeft() => RunOnSta(() =>
    {
        Assert.SkipUnless(Environment.GetEnvironmentVariable("LUNAR_REAL_ISLAND") == "1", "Set LUNAR_REAL_ISLAND=1 to run the real island.");
        var ui = Dispatcher.CurrentDispatcher;
        SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext(ui));
        // As in Lunar.exe, where "Themes/…" means Lunar's own files; WPF lets a test run say so only this way.
        typeof(System.Windows.Application).GetField("_resourceAssembly", BindingFlags.Static | BindingFlags.NonPublic)!.SetValue(null, typeof(App).Assembly);
        typeof(System.Windows.Navigation.BaseUriHelper).GetProperty("ResourceAssembly", BindingFlags.Static | BindingFlags.NonPublic)!.SetValue(null, typeof(App).Assembly);
        var app = new System.Windows.Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        foreach (var source in new[] { "Themes/Colors.Dark.xaml", "Themes/Typography.xaml", "Themes/Spacing.xaml", "Themes/Components.xaml", "Controls/ControlStyles.xaml" })
            app.Resources.MergedDictionaries.Add(new ResourceDictionary { Source = new Uri(source, UriKind.Relative) });

        DockRig.WakeAccessibility();

        void Post(Action work)
        {
            if (ui.CheckAccess())
                work();
            else
                ui.BeginInvoke(work);
        }

        var settings = LunarSettings.Defaults;
        using var shared = ServiceRegistration.BuildServiceProvider(services =>
        {
            services.AddSingleton<IDiagnosticLog>(new NullLog());
            // No notifications: Do Not Disturb of this PC stays as it is.
            services.AddSingleton<ISettingsRepository>(new SettingsWindowTests.Repository { Stored = settings with { Notifications = settings.Notifications with { Enabled = false } } });
        });
        var service = shared.GetRequiredService<SettingsService>();
        DockRig.Until(() => service.LoadAsync(CancellationToken.None).IsCompleted);
        using var capture = new CaptureExclusionGuard(shared.GetRequiredService<ICaptureExclusion>());
        using var glass = new GlassPolicy(shared.GetRequiredService<ISystemThemeSource>(), capture, Post);
        using var card = new TranslationSettingsViewModel(service, shared.GetRequiredService<Lunar.Application.Abstractions.Translate.ITranslationKeyStore>(),
            shared.GetRequiredService<Lunar.Application.Abstractions.Translate.ITextTranslator>(), shared.GetRequiredService<IGlobalShortcut>(), Post, null);
        using var translate = new TranslateCoordinator(shared.GetRequiredService<Lunar.Application.Translate.ScreenTranslationService>(), shared.GetRequiredService<IGlobalShortcut>(),
            service, card, Post, () => { }, () => "en", (_, _) => { });

        // WPF keeps the lists that were shown last for a while, and with them these models, until other lists have come and gone.
        string[] aWhile = ["_notes", "_pomodoro", "_pomodoroPage"];
        var all = new List<List<(string Name, WeakReference Object)>>();
        for (var round = 1; round <= 5; round++)
        {
            var left = Run(shared, glass, capture, translate, Post);
            all.Add(left);
            DockRig.Collect();
            var alive = Alive(left);
            output.WriteLine($"round {round}: {GC.GetTotalMemory(true) / 1048576.0:0.0} MB in objects; still there: {(alive.Length == 0 ? "nothing" : string.Join(", ", alive))}");
            Assert.Empty(alive.Except(aWhile));
        }

        Assert.Empty(Alive(all[0]));

        Assert.False(((Lunar.Application.Shell.SharedWindowEnvironment)shared.GetRequiredService<IWindowEnvironment>()).IsListening);
        Assert.False(((Lunar.Application.Shell.SharedFullscreenMonitor)shared.GetRequiredService<IFullscreenMonitor>()).IsListening);
    });

    private static string[] Alive(IEnumerable<(string Name, WeakReference Object)> parts) => [.. parts.Where(part => part.Object.IsAlive).Select(part => part.Name)];

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static List<(string Name, WeakReference Object)> Run(IServiceProvider shared, GlassPolicy glass, CaptureExclusionGuard capture, TranslateCoordinator translate, Action<Action> post)
    {
        var island = new IslandPart(shared, glass, capture, translate,
            new IslandHost { Moved = () => { }, Changed = () => { }, WindowClosed = () => { }, OpenSettings = _ => { } }, post);
        var filled = island.InitializeAsync();
        DockRig.Until(() => filled.IsCompleted);
        island.Open();
        var end = Environment.TickCount64 + 1500;
        DockRig.Until(() => Environment.TickCount64 > end);

        var parts = typeof(IslandPart).GetFields(BindingFlags.Instance | BindingFlags.NonPublic)
            .Where(field => field.FieldType.IsClass && field.Name is not ("_settings" or "_log" or "_host" or "_post" or "_glass") && field.GetValue(island) is not null)
            .Select(field => (field.Name, new WeakReference(field.GetValue(island)))).ToList();
        parts.Add(("the part itself", new WeakReference(island)));

        var letGo = island.LetGoAsync();
        DockRig.Until(() => letGo.IsCompleted);
        var closed = island.DisposeAsync().AsTask();
        DockRig.Until(() => closed.IsCompleted);
        return parts;
    }

    private sealed class NullLog : IDiagnosticLog
    {
        public void Write(DiagnosticEvent diagnosticEvent)
        {
        }
    }
}
