using Lunar.Application.Abstractions.Settings;
using Lunar.Application.Abstractions.System;
using Lunar.Application.Settings;
using Lunar.Application.Settings.Models;
using Lunar.Application.Shell;
using Lunar.Application.Shell.UseCases;
using Lunar.Domain.Shared;
using Xunit;

namespace Lunar.Application.Tests.Shell;

/// <summary>BE-55, ADR-0032: the shortcut that opens the island, over the real SettingsService. Real registration is tested in Lunar.Windows.IntegrationTests.</summary>
public sealed class OpenIslandShortcutTests : IDisposable
{
    private sealed class Repository : ISettingsRepository
    {
        public LunarSettings Stored { get; set; } = LunarSettings.Defaults;

        public bool Fail { get; set; }

        public int Saves { get; private set; }

        public Task<Result<SettingsLoadResult>> LoadAsync(CancellationToken cancellationToken) =>
            Task.FromResult(Result.Success(new SettingsLoadResult(Stored, SettingsRecovery.None)));

        public Task<Result> SaveAsync(LunarSettings settings, CancellationToken cancellationToken)
        {
            if (Fail)
                return Task.FromResult(Result.Failure(new OperationError(ErrorCode.IoFailure, "No.")));
            Saves++;
            Stored = settings;
            return Task.FromResult(Result.Success());
        }
    }

    private sealed class Keys : IGlobalShortcut
    {
        public Shortcut? Current { get; private set; }

        /// <summary>Keys other apps hold.</summary>
        public HashSet<string> Taken { get; } = [];

        public ErrorCode Refusal { get; set; } = ErrorCode.AccessDenied;

        public bool Disposed { get; private set; }

        public int Listeners => Pressed?.GetInvocationList().Length ?? 0;

        public event Action? Pressed;

        public Task<Result> RegisterAsync(Shortcut shortcut, CancellationToken ct)
        {
            Current = null;
            if (Taken.Contains(shortcut.ToString()))
                return Task.FromResult(Result.Failure(new OperationError(Refusal, "No.")));
            Current = shortcut;
            return Task.FromResult(Result.Success());
        }

        public void Unregister() => Current = null;

        public void Press() => Pressed?.Invoke();

        public void Dispose()
        {
            Unregister();
            Disposed = true;
        }
    }

    private readonly Repository _repository = new();
    private readonly Keys _keys = new();
    private readonly SettingsService _settings;
    private readonly OpenIslandShortcut _shortcut;

    public OpenIslandShortcutTests()
    {
        _settings = new SettingsService(_repository);
        _shortcut = new OpenIslandShortcut(_keys, _settings);
    }

    public void Dispose()
    {
        _shortcut.Dispose();
        _settings.Dispose();
    }

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private async Task<OpenShortcutState> Start(Func<LunarSettings, LunarSettings>? change = null)
    {
        _repository.Stored = change?.Invoke(LunarSettings.Defaults) ?? LunarSettings.Defaults;
        await _settings.LoadAsync(Ct);
        return await _shortcut.StartAsync(Ct);
    }

    private async Task Until(Func<bool> done)
    {
        for (var i = 0; i < 300 && !done(); i++)
            await Task.Delay(10, Ct);
        Assert.True(done());
    }

    [Fact]
    public async Task ByDefaultCtrlAltLIsRegisteredAndReportsEachPress()
    {
        Assert.Equal(OpenShortcutState.Working, await Start());
        Assert.Equal("Ctrl+Alt+L", _keys.Current!.ToString());
        var presses = 0;
        _shortcut.Pressed += () => presses++;
        _keys.Press();
        _keys.Press();
        Assert.Equal(2, presses);
    }

    [Fact]
    public async Task KeysAnotherAppHoldsAreSaidAndLunarStartsAnyway()
    {
        _keys.Taken.Add("Ctrl+Alt+L");
        Assert.Equal(OpenShortcutState.TakenByAnotherApp, await Start());
        Assert.Null(_keys.Current);

        Assert.Equal(OpenShortcutState.Working, (await _shortcut.ChangeAsync("ctrl + alt + k", Ct)).Value);
        Assert.Equal("Ctrl+Alt+K", _repository.Stored.Island.OpenShortcut);
        Assert.Equal("Ctrl+Alt+K", _keys.Current!.ToString());
    }

    [Fact]
    public async Task AnotherRefusalByWindowsIsToldApart()
    {
        _keys.Taken.Add("Ctrl+Alt+L");
        _keys.Refusal = ErrorCode.Unexpected;
        Assert.Equal(OpenShortcutState.Refused, await Start());
    }

    [Fact]
    public async Task TranslationsKeysAndKeysLunarDoesNotAcceptAreRefusedBeforeSaving()
    {
        await Start();
        Assert.Equal(OpenShortcutState.UsedByTranslation, (await _shortcut.ChangeAsync("Alt+Ctrl+T", Ct)).Value);
        Assert.Equal(OpenShortcutState.NotAccepted, (await _shortcut.ChangeAsync("L", Ct)).Value);
        Assert.Equal(OpenShortcutState.NotAccepted, (await _shortcut.ChangeAsync(null, Ct)).Value);

        Assert.Equal("Ctrl+Alt+L", _repository.Stored.Island.OpenShortcut);
        Assert.Equal("Ctrl+Alt+L", _keys.Current!.ToString()); // the one in use stays
        Assert.Equal(OpenShortcutState.Working, _shortcut.State);
    }

    [Fact]
    public async Task ASaveThatFailsKeepsTheShortcutInUse()
    {
        await Start();
        _repository.Fail = true;
        Assert.Equal(ErrorCode.IoFailure, (await _shortcut.ChangeAsync("Ctrl+Alt+K", Ct)).Error!.Code);
        Assert.Equal("Ctrl+Alt+L", _keys.Current!.ToString());
    }

    [Fact]
    public async Task WithoutAnIslandTheKeysAreFree() // FE-79
    {
        await Start();
        await _settings.UpdateAsync(s => s with { Island = s.Island with { Enabled = false } }, Ct);
        await Until(() => _shortcut.State == OpenShortcutState.Off);
        Assert.Null(_keys.Current);

        await _settings.UpdateAsync(s => s with { Island = s.Island with { Enabled = true } }, Ct);
        await Until(() => _shortcut.State == OpenShortcutState.Working);
        Assert.NotNull(_keys.Current);
    }

    [Fact]
    public async Task TheSwitchReleasesAndTakesTheKeysAtOnce()
    {
        await Start();
        var changes = 0;
        _shortcut.StateChanged += () => Interlocked.Increment(ref changes);

        await _settings.UpdateAsync(s => s with { Island = s.Island with { OpenShortcutEnabled = false } }, Ct);
        await Until(() => _shortcut.State == OpenShortcutState.Off);
        Assert.Null(_keys.Current);

        await _settings.UpdateAsync(s => s with { Island = s.Island with { OpenShortcutEnabled = true } }, Ct);
        await Until(() => _shortcut.State == OpenShortcutState.Working);
        Assert.NotNull(_keys.Current);
        await Until(() => changes == 2);
    }

    [Fact]
    public async Task ASettingsFileWithTheSameKeysTwiceLeavesThemToTranslationUntilTheyDiffer()
    {
        Assert.Equal(OpenShortcutState.UsedByTranslation, await Start(s => s with { Island = s.Island with { OpenShortcut = "Ctrl+Alt+T" } }));
        Assert.Null(_keys.Current);

        await _settings.UpdateAsync(s => s with { Translate = s.Translate with { Shortcut = "Ctrl+Alt+Y" } }, Ct);
        Assert.Null(_keys.Current); // translation first lets go of them
        await Until(() => _shortcut.State == OpenShortcutState.Working);
        Assert.Equal("Ctrl+Alt+T", _keys.Current!.ToString());

        await _settings.UpdateAsync(s => s with { Translate = s.Translate with { Shortcut = "Ctrl+Alt+T" } }, Ct);
        await Until(() => _shortcut.State == OpenShortcutState.UsedByTranslation);
        Assert.Null(_keys.Current);
    }

    [Fact]
    public async Task AnUnrelatedSettingDoesNotTouchTheShortcut()
    {
        await Start();
        _keys.Taken.Add("Ctrl+Alt+L"); // a new registration would now fail
        await _settings.UpdateAsync(s => s with { Appearance = s.Appearance with { ReduceMotion = true } }, Ct);
        await Task.Delay(50, Ct);
        Assert.Equal(OpenShortcutState.Working, _shortcut.State);
        Assert.NotNull(_keys.Current);
    }

    [Fact]
    public async Task ClosingReleasesTheKeysAndNothingIsReportedAfterwards()
    {
        await Start();
        var presses = 0;
        _shortcut.Pressed += () => presses++;
        _shortcut.Dispose();
        _shortcut.Dispose();
        Assert.True(_keys.Disposed);
        Assert.Equal(0, _keys.Listeners);
        _keys.Press();
        await _settings.UpdateAsync(s => s with { Island = s.Island with { OpenShortcut = "Ctrl+Alt+K" } }, Ct);
        await Task.Delay(50, Ct);
        Assert.Equal(0, presses);
        Assert.Null(_keys.Current);
    }
}
