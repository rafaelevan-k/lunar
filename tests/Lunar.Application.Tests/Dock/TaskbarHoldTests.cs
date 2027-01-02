using Lunar.Application.Abstractions.Shell;
using Lunar.Application.Abstractions.System;
using Lunar.Application.Dock;
using Lunar.Application.Shell.Models;
using Lunar.Domain.Shared;
using Xunit;

namespace Lunar.Application.Tests.Dock;

// BE-74: the Windows taskbar always comes back as the user had it.
public sealed class TaskbarHoldTests : IDisposable
{
    private static readonly PixelRect Main = new(0, 0, 1920, 1080);
    private static readonly PixelRect Second = new(1920, 0, 1280, 720);
    private readonly List<string> _calls = [];
    private readonly FakeTaskbar _taskbar;
    private readonly FakeMarker _marker;
    private readonly FakeGuard _guard;
    private readonly TaskbarHold _hold;

    public TaskbarHoldTests()
    {
        _taskbar = new FakeTaskbar(_calls);
        _marker = new FakeMarker(_calls);
        _guard = new FakeGuard(_calls);
        _hold = new TaskbarHold(_taskbar, _marker, _guard, 42);
    }

    public void Dispose() => _hold.Dispose();

    [Theory]
    [InlineData(false, "42;0")]
    [InlineData(true, "42;1")]
    public async Task WhatTheUserHadComesBack(bool before, string marker)
    {
        _taskbar.Hides = before;

        await _hold.HoldAsync(Main);
        Assert.True(_hold.IsHeld);
        Assert.True(_taskbar.Away);
        Assert.Equal(marker, _marker.Token);
        Assert.Equal(["save", "guard", "aside", "watch"], _calls); // the repair is ready before anything changes

        await _hold.LetGoAsync();
        Assert.False(_hold.IsHeld);
        Assert.False(_taskbar.Away);
        Assert.Equal(before, _taskbar.Hides);
        Assert.Null(_marker.Token);
        Assert.False(_guard.Runs);
    }

    [Fact]
    public async Task ClosingPutsItBackAndHoldsNothingAgain()
    {
        await _hold.HoldAsync(Main);
        await _hold.ShutdownAsync();
        await _hold.HoldAsync(Main);

        Assert.False(_taskbar.Away);
        Assert.Null(_marker.Token);
        Assert.False(_guard.Runs);
    }

    [Fact]
    public async Task AskingTwiceDoesItOnce()
    {
        await _hold.LetGoAsync();
        Assert.Empty(_calls);
        await _hold.HoldAsync(Main);
        await _hold.HoldAsync(Main);
        Assert.Single(_calls, "aside");
    }

    [Fact]
    public async Task ItFollowsTheDockToAnotherDisplay() // FE-77
    {
        await _hold.HoldAsync(Main);
        await _hold.HoldAsync(Second);
        Assert.Equal(Second, _taskbar.From);
        Assert.Equal(["save", "guard", "aside", "watch", "aside"], _calls); // what the user had is remembered once

        _taskbar.Renew(); // as Windows does when the displays change
        await Until(() => _calls.Count(c => c == "aside") == 3);
        Assert.Equal(Second, _taskbar.From);

        await _hold.LetGoAsync();
        Assert.False(_taskbar.Away);
        Assert.False(_taskbar.Hides);
    }

    [Fact]
    public async Task ATaskbarThatStaysOnTheOtherDisplayIsPutBackAndTold()
    {
        var lost = 0;
        _hold.Lost += () => lost++;
        await _hold.HoldAsync(Main);
        _taskbar.Refuses = true;
        await _hold.HoldAsync(Second);
        Assert.Equal((1, false, false), (lost, _hold.IsHeld, _taskbar.Hides));
        Assert.Null(_marker.Token);
    }

    [Fact]
    public async Task ATaskbarThatDoesNotStepAsideStays()
    {
        _taskbar.Refuses = true;

        await _hold.HoldAsync(Main);

        Assert.False(_hold.IsHeld);
        Assert.False(_taskbar.Away);
        Assert.False(_taskbar.Hides);
        Assert.Null(_marker.Token);
        Assert.False(_guard.Runs);
    }

    [Fact]
    public async Task WithoutAMarkerNothingIsTouched()
    {
        _marker.Fails = true;
        await _hold.HoldAsync(Main);
        Assert.False(_hold.IsHeld);
        Assert.DoesNotContain("aside", _calls);
    }

    [Fact]
    public async Task WithoutAGuardItStillWorks()
    {
        _guard.Fails = true;
        await _hold.HoldAsync(Main);
        Assert.True(_hold.IsHeld);
    }

    [Fact]
    public async Task ANewTaskbarStepsAsideTooAndTheFirstChoiceStillComesBack()
    {
        await _hold.HoldAsync(Main);
        _taskbar.Renew();
        await Until(() => _calls.Count(c => c == "aside") == 2);
        Assert.True(_taskbar.Away);

        await _hold.LetGoAsync();
        Assert.False(_taskbar.Hides);
        _taskbar.Renew();
        await _hold.LetGoAsync(); // after whatever the event started
        Assert.Equal(2, _calls.Count(c => c == "aside"));
    }

    [Fact]
    public async Task ANewTaskbarThatStaysIsPutBackWhole()
    {
        await _hold.HoldAsync(Main);
        _taskbar.Refuses = true;
        _taskbar.Renew();
        await Until(() => !_hold.IsHeld);
        Assert.False(_taskbar.Away);
        Assert.Null(_marker.Token);
    }

    [Theory]
    [InlineData("7;0", false)]
    [InlineData("7;1", true)]
    [InlineData("damaged", false)]
    public async Task TheNextStartRepairsAnUnexpectedStop(string marker, bool hides)
    {
        _marker.Token = marker;
        _taskbar.Hides = true;
        _taskbar.Away = true;

        await _hold.RecoverAsync();

        Assert.False(_taskbar.Away);
        Assert.Equal(hides, _taskbar.Hides);
        Assert.Null(_marker.Token);
    }

    [Fact]
    public async Task AFailedRestoreIsRememberedAndNeverMistakenForTheUsersChoice()
    {
        await _hold.HoldAsync(Main);
        _taskbar.Missing = true; // Explorer is not running at this moment
        await _hold.LetGoAsync();
        Assert.Equal("42;0", _marker.Token);
        Assert.True(_guard.Runs);

        _taskbar.Missing = false;
        await _hold.HoldAsync(Main);
        await _hold.LetGoAsync();
        Assert.False(_taskbar.Hides);
        Assert.Null(_marker.Token);
    }

    [Fact]
    public async Task AGuardRepairsOnlyItsOwn()
    {
        _marker.Token = "42;0";
        _taskbar.Hides = _taskbar.Away = true;

        Assert.False((await TaskbarHold.RepairAsync(_taskbar, _marker, 41, TestContext.Current.CancellationToken)).Value);
        Assert.True(_taskbar.Away);
        Assert.True((await TaskbarHold.RepairAsync(_taskbar, _marker, 42, TestContext.Current.CancellationToken)).Value);
        Assert.False(_taskbar.Away);
        Assert.False((await TaskbarHold.RepairAsync(_taskbar, _marker, null, TestContext.Current.CancellationToken)).Value);
    }

    private static async Task Until(Func<bool> condition)
    {
        for (var i = 0; !condition() && i < 1000; i++)
            await Task.Delay(5, TestContext.Current.CancellationToken);
        Assert.True(condition());
    }

    private sealed class FakeTaskbar(List<string> calls) : ITaskbarControl
    {
        public bool Hides { get; set; }
        public bool Away { get; set; }
        public bool Refuses { get; set; }
        public bool Missing { get; set; }

        public event Action? Renewed;

        public Result<bool> HidesItself() => Result.Success(Hides);

        public PixelRect? From { get; private set; }

        public Task<Result> StepAsideAsync(PixelRect display, CancellationToken ct)
        {
            calls.Add("aside");
            From = display;
            Hides = true;
            Away = !Refuses;
            return Task.FromResult(Refuses ? Result.Failure(new OperationError(ErrorCode.Unsupported, "no")) : Result.Success());
        }

        public Result PutBack(bool hidesItself)
        {
            if (Missing)
                return Result.Failure(new OperationError(ErrorCode.DeviceUnavailable, "no"));
            Away = false;
            Hides = hidesItself;
            return Result.Success();
        }

        public Result Watch()
        {
            calls.Add("watch");
            return Result.Success();
        }

        public void StopWatching()
        {
        }

        public void Renew()
        {
            Away = false;
            Renewed?.Invoke();
        }

        public void Dispose()
        {
        }
    }

    private sealed class FakeGuard(List<string> calls) : ITaskbarGuard
    {
        public bool Runs { get; private set; }
        public bool Fails { get; set; }

        public Result Start()
        {
            calls.Add("guard");
            Runs = !Fails;
            return Fails ? Result.Failure(new OperationError(ErrorCode.IoFailure, "no")) : Result.Success();
        }

        public void Stop() => Runs = false;

        public void Dispose()
        {
        }
    }

    private sealed class FakeMarker(List<string> calls) : IFocusSessionMarker
    {
        public string? Token { get; set; }
        public bool Fails { get; set; }

        public Task<Result<string?>> ReadAsync(CancellationToken ct) => Task.FromResult(Result.Success(Token));

        public Task<Result> SaveAsync(string restoreToken, CancellationToken ct)
        {
            if (Fails)
                return Task.FromResult(Result.Failure(new OperationError(ErrorCode.IoFailure, "no")));
            calls.Add("save");
            Token = restoreToken;
            return Task.FromResult(Result.Success());
        }

        public Task<Result> ClearAsync(CancellationToken ct)
        {
            Token = null;
            return Task.FromResult(Result.Success());
        }
    }
}
