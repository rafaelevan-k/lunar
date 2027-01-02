using Lunar.Application.Abstractions.Shell;
using Lunar.Application.Shell;
using Lunar.Application.Shell.Models;
using Lunar.Domain.Shared;
using Xunit;

namespace Lunar.Application.Tests.Shell;

/// <summary>FE-79: one listener for the island, the dock and the tray, and none while all of them are off.</summary>
public sealed class SharedWatchesTests
{
    private readonly List<FakeDisplays> _made = [];

    private FakeDisplays Make()
    {
        var made = new FakeDisplays { Refuses = _refuse };
        _made.Add(made);
        return made;
    }

    private bool _refuse;

    private IEnumerable<FakeDisplays> Listening => _made.Where(d => d.Started && !d.IsDisposed);

    [Fact]
    public void NothingListensBeforeSomeoneFollows()
    {
        using var shared = new SharedWindowEnvironment(Make);

        Assert.True(shared.GetDisplays().IsSuccess);
        Assert.True(shared.Start().IsSuccess);
        Assert.False(shared.IsListening);
        Assert.Empty(Listening);
    }

    [Fact]
    public void AllFollowersShareOneListenerThatEndsWithTheLast()
    {
        using var shared = new SharedWindowEnvironment(Make);
        int first = 0, second = 0;
        void First() => first++;
        void Second() => second++;

        shared.DisplaysChanged += First;
        Assert.True(shared.Start().IsSuccess);
        shared.DisplaysChanged += Second;
        Assert.True(shared.Start().IsSuccess);
        var listener = Assert.Single(Listening);
        listener.Raise();
        Assert.Equal((1, 1), (first, second));

        shared.DisplaysChanged -= First;
        Assert.True(shared.IsListening);
        listener.Raise();
        Assert.Equal((1, 2), (first, second));

        shared.DisplaysChanged -= Second;
        Assert.False(shared.IsListening);
        Assert.True(listener.IsDisposed);
        Assert.True(shared.GetDisplays().IsSuccess); // asking still works

        // And again, as when the dock is switched on later; the one that is gone is not heard any more.
        shared.DisplaysChanged += First;
        Assert.True(shared.Start().IsSuccess);
        Assert.NotSame(listener, Assert.Single(Listening));
        listener.Raise();
        Assert.Equal(1, first);
    }

    [Fact]
    public void AListenerThatCannotStartIsToldAndTriedAgain()
    {
        using var shared = new SharedWindowEnvironment(Make);
        shared.DisplaysChanged += () => { };
        _refuse = true;
        Assert.Equal(ErrorCode.IoFailure, shared.Start().Error!.Code);
        Assert.False(shared.IsListening);
        Assert.True(_made[^1].IsDisposed);

        _refuse = false;
        Assert.True(shared.Start().IsSuccess);
        Assert.True(shared.IsListening);
    }

    [Fact]
    public void OneFollowerThatFailsDoesNotKeepTheNewsFromTheOthers()
    {
        using var shared = new SharedWindowEnvironment(Make);
        var told = 0;
        shared.DisplaysChanged += () => throw new InvalidOperationException();
        shared.DisplaysChanged += () => told++;
        shared.Start();

        Assert.Throws<AggregateException>(Listening.Single().Raise); // the adapter logs it
        Assert.Equal(1, told);
    }

    [Fact]
    public void ClosingEndsEverything()
    {
        var shared = new SharedWindowEnvironment(Make);
        shared.DisplaysChanged += () => { };
        shared.Start();
        shared.Dispose();
        shared.Dispose();

        Assert.All(_made, made => Assert.True(made.IsDisposed));
        Assert.True(shared.Start().IsFailure);
    }

    [Fact]
    public void TheFullScreenMonitorIsSharedTheSameWay()
    {
        var made = new List<FakeFullscreen>();
        using var shared = new SharedFullscreenMonitor(() =>
        {
            made.Add(new FakeFullscreen());
            return made[^1];
        });
        var told = 0;
        void Told() => told++;
        shared.Changed += Told;
        shared.Start();
        made[^1].Raise();
        Assert.Equal((1, true), (told, shared.IsListening));
        Assert.True(shared.IsFullscreen("one").Value);

        shared.Changed -= Told;
        Assert.False(shared.IsListening);
        Assert.True(made[^1].IsDisposed);
        Assert.True(shared.IsFullscreen("one").Value);
    }

    private sealed class FakeDisplays : IWindowEnvironment
    {
        public bool Refuses { get; init; }

        public bool Started { get; private set; }

        public bool IsDisposed { get; private set; }

        public event Action? DisplaysChanged;

        public void Raise() => DisplaysChanged?.Invoke();

        public Result Start()
        {
            Assert.False(Started); // as the adapter: once
            Started = true;
            return Refuses ? Result.Failure(new OperationError(ErrorCode.IoFailure, "no")) : Result.Success();
        }

        public Result<IReadOnlyList<DisplayInfo>> GetDisplays() => Result.Success<IReadOnlyList<DisplayInfo>>([DisplayInfo.Fallback]);

        public void Dispose() => IsDisposed = true;
    }

    private sealed class FakeFullscreen : IFullscreenMonitor
    {
        public bool IsDisposed { get; private set; }

        public event Action? Changed;

        public void Raise() => Changed?.Invoke();

        public Result Start() => Result.Success();

        public Result<bool> IsFullscreen(string displayId) => Result.Success(true);

        public void Dispose() => IsDisposed = true;
    }
}
