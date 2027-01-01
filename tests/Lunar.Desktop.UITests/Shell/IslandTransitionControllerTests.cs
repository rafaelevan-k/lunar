using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Threading;
using Lunar.Application.Abstractions.Diagnostics;
using Lunar.Application.Abstractions.Shell;
using Lunar.Application.Settings.Models;
using Lunar.Application.Shell.Models;
using Lunar.Desktop.Shell;
using Lunar.Domain.Shared;
using Xunit;

namespace Lunar.Desktop.UITests.Shell;

// Real windows on an STA thread with a fake display environment. The animations run on WPF's own clock, so the tests
// pump the dispatcher until the state settles (bounded by a timeout) instead of sleeping for a fixed time.
public sealed class IslandTransitionControllerTests
{
    private sealed record Rig(IslandWindow Window, IslandViewModel ViewModel, IslandPositionController Position, IslandTransitionController Transition, Border Pill)
        : IDisposable
    {
        public void Dispose()
        {
            Transition.Dispose();
            Position.Dispose();
            Window.Close();
        }
    }

    private static Rig Start(bool reduceMotion)
    {
        var window = new IslandWindow();
        var viewModel = new IslandViewModel();
        window.DataContext = viewModel;
        using (var stream = System.IO.File.OpenRead(System.IO.Path.Combine(Themes.ThemeTokenTests.DesktopDirectory, "Themes", "Spacing.xaml")))
            window.Resources.MergedDictionaries.Add((ResourceDictionary)System.Windows.Markup.XamlReader.Load(stream));
        _ = new WindowInteropHelper(window).EnsureHandle();
        var display = new DisplayInfo("\\\\.\\DISPLAY1", true, new PixelRect(0, 0, 1920, 1080), new PixelRect(0, 0, 1920, 1040), 96, 96);
        var position = new IslandPositionController(window, viewModel, new FakeEnvironment(display), new FakeLog(), new IslandSettings());
        var transition = new IslandTransitionController(window, viewModel, reduceMotion);
        position.Start();
        window.Show();
        return new Rig(window, viewModel, position, transition, Assert.IsType<Border>(window.FindName("Pill")));
    }

    private static void Pump(Func<bool> until, int timeoutMs = 3000)
    {
        var end = DateTime.UtcNow.AddMilliseconds(timeoutMs);
        while (!until() && DateTime.UtcNow < end)
        {
            Dispatcher.CurrentDispatcher.Invoke(DispatcherPriority.Background, new Action(() => { }));
            Thread.Sleep(5);
        }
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
            throw new InvalidOperationException("WPF transition check failed.", failure);
    }

    // An idle pill rests at its own size in the middle of the window (FE-33); an expanded one fills the window.
    private static bool PillIsAtRest(Border pill, bool idle) =>
        (idle
            ? pill.Width == IslandLayout.IdleWidth && pill.Height == IslandLayout.IdleHeight && pill.HorizontalAlignment == HorizontalAlignment.Center && pill.VerticalAlignment == VerticalAlignment.Top
            : double.IsNaN(pill.Width) && double.IsNaN(pill.Height) && pill.HorizontalAlignment == HorizontalAlignment.Stretch && pill.VerticalAlignment == VerticalAlignment.Stretch);

    [Fact]
    public void ReducedMotionPlacesThePillAtOnceAndCompletesOnTheNextDispatcherTurn() => RunOnSta(() =>
    {
        using var rig = Start(reduceMotion: true);

        rig.ViewModel.Toggle();

        // Immediately: the transition is not completed from inside the notification that started it.
        Assert.Equal(IslandVisualState.Expanding, rig.ViewModel.State);
        Assert.Equal(380d, rig.Pill.Width);
        Assert.Equal(320d, rig.Pill.Height);
        Assert.False(rig.Window.IsMoving); // no animation

        Pump(() => rig.ViewModel.State == IslandVisualState.Expanded, 1000);
        Assert.Equal(IslandVisualState.Expanded, rig.ViewModel.State);
        Assert.True(PillIsAtRest(rig.Pill, idle: false));
        Assert.Equal(380d, rig.Window.PanelSize.Width);

        rig.ViewModel.Toggle();
        Assert.Equal(160d, rig.Pill.Width);
        Assert.Equal(36d, rig.Pill.Height);
        Pump(() => rig.ViewModel.State == IslandVisualState.Idle, 1000);
        Assert.Equal(IslandVisualState.Idle, rig.ViewModel.State);
        Assert.True(PillIsAtRest(rig.Pill, idle: true));
        Assert.Equal(380d, rig.Window.PanelSize.Width);
        Assert.Equal(36d, rig.Window.PanelSize.Height);
    });

    [Fact]
    public void TheMotionSettingCanChangeBetweenTwoTransitions() => RunOnSta(() =>
    {
        using var rig = Start(reduceMotion: false);
        rig.Transition.SetReduceMotion(true);

        rig.ViewModel.Toggle();

        Assert.Equal(380d, rig.Pill.Width); // placed at once: reduced motion now applies
        Assert.False(rig.Window.IsMoving);
        Pump(() => rig.ViewModel.State == IslandVisualState.Expanded, 1000);
        Assert.Equal(IslandVisualState.Expanded, rig.ViewModel.State);

        rig.Transition.SetReduceMotion(false);
        rig.ViewModel.Toggle();

        Assert.True(rig.Window.IsMoving); // and now it glides again
        Pump(() => rig.ViewModel.State == IslandVisualState.Idle, 3000);
        Assert.Equal(IslandVisualState.Idle, rig.ViewModel.State);
    });

    [Fact]
    public void AnimatedExpansionAndCollapseRunToTheirEndStates() => RunOnSta(() =>
    {
        using var rig = Start(reduceMotion: false);

        rig.ViewModel.Toggle();
        Assert.Equal(IslandVisualState.Expanding, rig.ViewModel.State);
        Assert.True(rig.Window.IsMoving);
        Assert.Equal(380d, rig.Window.PanelSize.Width); // the window is already at the expanded size while the pill grows

        // The pill really grows from the idle size: sizes in between are rendered, and it never starts at full size.
        var heights = new List<double>();
        Pump(() =>
        {
            heights.Add(rig.Window.OutlineSize.Height);
            return rig.ViewModel.State == IslandVisualState.Expanded;
        });
        Assert.Contains(heights, h => h is > 60 and < 300);
        Assert.True(heights[0] < 100, $"The first rendered height was {heights[0]}, expected near the idle 36.");
        Assert.Equal(heights.Order(), heights); // grows, never shrinks, until it arrives
        Assert.Equal(IslandVisualState.Expanded, rig.ViewModel.State);
        Assert.True(rig.Window.IsMoving); // it can be used already, during the last small swing
        Pump(() => !rig.Window.IsMoving);
        Assert.True(PillIsAtRest(rig.Pill, idle: false));

        rig.ViewModel.Toggle();
        Assert.Equal(IslandVisualState.Collapsing, rig.ViewModel.State);
        Assert.Equal(380d, rig.Window.PanelSize.Width); // the window keeps its width throughout (FE-33)
        Pump(() => rig.ViewModel.State == IslandVisualState.Idle);

        Assert.Equal(IslandVisualState.Idle, rig.ViewModel.State);
        Assert.True(PillIsAtRest(rig.Pill, idle: true));
        Assert.Equal(380d, rig.Window.PanelSize.Width);
        Assert.Equal(36d, rig.Window.PanelSize.Height);
    });

    // ADR-0035 §2: opening goes a little past the panel, inside the room the window has for it, and settles exactly.
    [Theory]
    [InlineData(1.0 / 30)]
    [InlineData(1.0 / 144)]
    public void OpeningGoesSlightlyPastThePanelAndSettles(double frame) => RunOnSta(() =>
    {
        using var rig = Start(reduceMotion: false);
        rig.ViewModel.Toggle();
        var highest = 0d;
        var widest = 0d;
        for (var i = 0; i < 1000 && rig.Window.IsMoving; i++)
        {
            rig.Window.Advance(frame);
            highest = Math.Max(highest, rig.Window.OutlineSize.Height);
            widest = Math.Max(widest, rig.Window.OutlineSize.Width);
        }

        Assert.False(rig.Window.IsMoving);
        Assert.InRange(highest, 320.1, 320 + IslandLayout.MotionRoom);
        Assert.InRange(widest, 380.1, 380 + (2 * IslandLayout.MotionRoom));
        Assert.Equal(new Size(380, 320), rig.Window.PanelSize);
        Assert.True(PillIsAtRest(rig.Pill, idle: false));
    });

    // §3: closing never makes the pill visibly smaller than it rests, or the eyes would be cut.
    [Fact]
    public void ClosingDoesNotSwingPastThePill() => RunOnSta(() =>
    {
        using var rig = Start(reduceMotion: false);
        rig.ViewModel.Toggle();
        while (rig.Window.IsMoving)
            rig.Window.Advance(1.0 / 60);
        rig.ViewModel.Toggle();
        var lowest = double.MaxValue;
        while (rig.Window.IsMoving)
        {
            rig.Window.Advance(1.0 / 144);
            lowest = Math.Min(lowest, rig.Window.OutlineSize.Height);
        }

        Assert.InRange(lowest, 35.5, 36.5);
        Assert.Equal(IslandVisualState.Idle, rig.ViewModel.State);
    });

    // §7: turning around keeps the size, so there is no jump.
    [Fact]
    public void TurningAroundStartsFromTheSizeOnScreen() => RunOnSta(() =>
    {
        using var rig = Start(reduceMotion: false);
        rig.ViewModel.Toggle();
        for (var i = 0; i < 6; i++)
            rig.Window.Advance(1.0 / 60);
        var before = rig.Window.OutlineSize;

        rig.ViewModel.Toggle();

        Assert.Equal(before, rig.Window.OutlineSize);
        rig.Window.Advance(1.0 / 60);
        Assert.InRange(Math.Abs(rig.Window.OutlineSize.Height - before.Height), 0, 40);
        Assert.InRange(before.Height, 60, 318);
    });

    // FR-SHL-02: the window's width and left edge never change, and the content is laid out once.
    [Fact]
    public void TheWindowAndTheContentKeepTheirSizeWhileTheOutlineMoves() => RunOnSta(() =>
    {
        using var rig = Start(reduceMotion: false);
        var (left, width) = (rig.Window.Left, rig.Window.Width);
        Assert.Equal(380 + (2 * IslandLayout.MotionRoom), width);
        rig.ViewModel.Toggle();
        while (rig.Window.IsMoving)
        {
            Assert.Equal(width, rig.Window.Width);
            Assert.InRange(rig.Window.Left, left - 0.5, left + 0.5); // the same physical pixel
            Assert.Equal((380d, 320d), (rig.Pill.Width, rig.Pill.Height));
            rig.Window.Advance(1.0 / 60);
        }
    });

    [Fact]
    public void AClickDuringAnimationReversesItAndOnlyTheReversalCompletes() => RunOnSta(() =>
    {
        using var rig = Start(reduceMotion: false);
        var states = new List<IslandVisualState>();
        rig.ViewModel.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(IslandViewModel.State))
                states.Add(rig.ViewModel.State);
        };

        rig.ViewModel.Toggle(); // Expanding
        Pump(() => rig.Window.OutlineSize.Height > 60, 1000); // part way
        Assert.Equal(IslandVisualState.Expanding, rig.ViewModel.State);
        rig.ViewModel.Toggle(); // reverse

        Pump(() => rig.ViewModel.State == IslandVisualState.Idle);

        Assert.Equal([IslandVisualState.Expanding, IslandVisualState.Collapsing, IslandVisualState.Idle], states);
        Assert.True(PillIsAtRest(rig.Pill, idle: true));
        Assert.Equal(380d, rig.Window.PanelSize.Width);
    });

    [Theory]
    [InlineData(false, 7)]
    [InlineData(false, 20)]
    [InlineData(true, 7)]
    [InlineData(true, 20)]
    public void RapidClicksSettleOnTheRightEndState(bool reduceMotion, int clicks) => RunOnSta(() =>
    {
        using var rig = Start(reduceMotion);

        for (var i = 0; i < clicks; i++)
        {
            Assert.True(rig.ViewModel.Toggle());
            Pump(() => false, 8); // a few milliseconds between clicks, so animations are caught mid-way
        }

        var expected = clicks % 2 == 1 ? IslandVisualState.Expanded : IslandVisualState.Idle;
        Pump(() => rig.ViewModel.State == expected && !rig.Window.IsMoving);

        Assert.Equal(expected, rig.ViewModel.State);
        Assert.Equal(0, rig.ViewModel.TransitionId);
        Assert.True(PillIsAtRest(rig.Pill, idle: expected == IslandVisualState.Idle));
        Assert.Equal(380d, rig.Window.PanelSize.Width);
    });

    [Fact]
    public void ThePillSizeDuringAnimationNeverChangesTheSizeTheWindowAsksFor() => RunOnSta(() =>
    {
        using var rig = Start(reduceMotion: false);
        rig.ViewModel.Toggle();
        var content = rig.Window.MeasureContent(new Size(1000, 1000));
        Pump(() => rig.Window.OutlineSize.Height > 60, 1000);

        var during = rig.Window.MeasureContent(new Size(1000, 1000));

        Assert.Equal(content, during);
    });

    [Fact]
    public void DisposeStopsAnimatingAndRestoresThePill() => RunOnSta(() =>
    {
        var rig = Start(reduceMotion: false);
        rig.ViewModel.Toggle();
        Assert.True(rig.Window.IsMoving);

        rig.Transition.Dispose();

        Assert.True(PillIsAtRest(rig.Pill, idle: false));
        rig.Transition.Dispose(); // idempotent
        rig.ViewModel.Toggle(); // no longer animated by the disposed controller
        Assert.False(rig.Window.IsMoving);
        rig.Position.Dispose();
        rig.Window.Close();
    });

    [Fact]
    public void EscapeIsBoundToCollapse() => RunOnSta(() =>
    {
        using var rig = Start(reduceMotion: true);
        rig.ViewModel.Toggle();
        Pump(() => rig.ViewModel.State == IslandVisualState.Expanded, 1000);

        var binding = rig.Window.InputBindings.OfType<KeyBinding>().Single();

        Assert.Equal(Key.Escape, binding.Key);
        Assert.Same(rig.ViewModel.CollapseCommand, binding.Command);
    });

    // FE-25: the position and transition controllers each listen to the island view model for as long as they live, and not a moment longer.
    [Fact]
    public void DisposingThePositionAndTransitionControllersLetsGoOfTheViewModel() => RunOnSta(() =>
    {
        var rig = Start(reduceMotion: true);
        var listening = Lifecycle.EventAudit.HandlerCount(rig.ViewModel, nameof(IslandViewModel.PropertyChanged));

        rig.Transition.Dispose();
        Assert.Equal(listening - 1, Lifecycle.EventAudit.HandlerCount(rig.ViewModel, nameof(IslandViewModel.PropertyChanged)));
        rig.Position.Dispose();
        Assert.Equal(listening - 2, Lifecycle.EventAudit.HandlerCount(rig.ViewModel, nameof(IslandViewModel.PropertyChanged)));

        rig.Transition.Dispose(); // disposing twice changes nothing
        rig.Position.Dispose();
        Assert.Equal(listening - 2, Lifecycle.EventAudit.HandlerCount(rig.ViewModel, nameof(IslandViewModel.PropertyChanged)));
        rig.Window.Close();
    });

    [Fact]
    public void ConstructorRejectsNulls() => RunOnSta(() =>
    {
        using var rig = Start(reduceMotion: true);
        Assert.Throws<ArgumentNullException>(() => new IslandTransitionController(null!, rig.ViewModel, false));
        Assert.Throws<ArgumentNullException>(() => new IslandTransitionController(rig.Window, null!, false));
    });

    private sealed class FakeEnvironment(DisplayInfo display) : IWindowEnvironment
    {
        public event Action? DisplaysChanged
        {
            add { }
            remove { }
        }

        public Result Start() => Result.Success();

        public Result<IReadOnlyList<DisplayInfo>> GetDisplays() => Result.Success<IReadOnlyList<DisplayInfo>>([display]);

        public void Dispose()
        {
        }
    }

    private sealed class FakeLog : IDiagnosticLog
    {
        public void Write(DiagnosticEvent diagnosticEvent)
        {
        }
    }
}
