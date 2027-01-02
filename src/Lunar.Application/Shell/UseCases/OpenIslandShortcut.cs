using Lunar.Application.Abstractions.Diagnostics;
using Lunar.Application.Abstractions.System;
using Lunar.Application.Settings;
using Lunar.Application.Settings.Models;
using Lunar.Domain.Shared;

namespace Lunar.Application.Shell.UseCases;

/// <summary>Whether the shortcut that opens the island works, or why not (ADR-0032 §5). Settings says each one in words.</summary>
public enum OpenShortcutState
{
    /// <summary>Turned off by the user, or there is no island to open.</summary>
    Off,

    Working,

    /// <summary>Lunar does not accept these keys: a modifier is missing, or the key is not a letter, digit, F1–F12 or Space.</summary>
    NotAccepted,

    /// <summary>Lunar's screen translation uses the same keys.</summary>
    UsedByTranslation,

    /// <summary>Another app holds these keys.</summary>
    TakenByAnotherApp,

    /// <summary>Windows refused for another reason.</summary>
    Refused
}

/// <summary>
/// The global shortcut that opens the island (ADR-0032, BE-55). It owns its own <see cref="IGlobalShortcut"/>, so translation's shortcut is never
/// touched, and follows <c>island.enabled</c>, <c>island.openShortcutEnabled</c>, <c>island.openShortcut</c> and <c>translate.shortcut</c>. Keys that do not work never keep
/// Lunar from starting. Callable from any thread; both events may come from any thread.
/// </summary>
public sealed class OpenIslandShortcut : IDisposable
{
    /// <summary>After translation's keys changed, it needs a moment to let go of the old ones, which may be the ones wanted here.</summary>
    public static readonly TimeSpan TranslationSettleTime = TimeSpan.FromMilliseconds(500);

    private readonly IGlobalShortcut _shortcut;
    private readonly SettingsService _settings;
    private readonly TimeProvider _time;
    private readonly IDiagnosticLog? _log;
    private readonly SemaphoreSlim _oneAtATime = new(1, 1);
    private readonly CancellationTokenSource _lifetime = new();
    private int _started;
    private int _disposed;
    private volatile OpenShortcutState _state = OpenShortcutState.Off;

    public OpenIslandShortcut(IGlobalShortcut shortcut, SettingsService settings, TimeProvider? time = null, IDiagnosticLog? log = null)
    {
        ArgumentNullException.ThrowIfNull(shortcut);
        ArgumentNullException.ThrowIfNull(settings);
        _shortcut = shortcut;
        _settings = settings;
        _time = time ?? TimeProvider.System;
        _log = log;
    }

    public OpenShortcutState State => _state;

    public event Action? StateChanged;

    /// <summary>The user pressed the shortcut. Handlers must marshal to the UI.</summary>
    public event Action? Pressed;

    /// <summary>Registers the shortcut the settings name, if any, and follows the settings from then on. Call once.</summary>
    public async Task<OpenShortcutState> StartAsync(CancellationToken ct)
    {
        if (Interlocked.Exchange(ref _started, 1) == 0)
        {
            _shortcut.Pressed += OnPressed;
            _settings.Changed += OnSettingsChanged;
        }

        await ApplyAsync(ct).ConfigureAwait(false);
        return State;
    }

    /// <summary>
    /// What is wrong with <paramref name="text"/> as the shortcut that opens the island, before it is saved: <see cref="OpenShortcutState.NotAccepted"/>,
    /// <see cref="OpenShortcutState.UsedByTranslation"/>, or <see cref="OpenShortcutState.Working"/> when nothing is known against it.
    /// </summary>
    public static OpenShortcutState Check(string? text, LunarSettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);
        if (ShortcutRules.Parse(text) is not { } shortcut)
            return OpenShortcutState.NotAccepted;
        return shortcut == ShortcutRules.Parse(settings.Translate.Shortcut) ? OpenShortcutState.UsedByTranslation : OpenShortcutState.Working;
    }

    /// <summary>
    /// Saves other keys and registers them. Keys that <see cref="Check"/> refuses are not saved, and the shortcut in use stays. Fails only when the
    /// settings cannot be saved.
    /// </summary>
    public async Task<Result<OpenShortcutState>> ChangeAsync(string? text, CancellationToken ct)
    {
        var refused = OpenShortcutState.Working;
        var saved = await _settings.UpdateAsync(
            s =>
            {
                refused = Check(text, s);
                return refused == OpenShortcutState.Working ? s with { Island = s.Island with { OpenShortcut = ShortcutRules.Parse(text)!.ToString() } } : s;
            },
            ct).ConfigureAwait(false);
        if (saved.IsFailure)
            return Result.Failure<OpenShortcutState>(saved.Error!);
        if (refused != OpenShortcutState.Working)
            return Result.Success(refused);

        await ApplyAsync(ct).ConfigureAwait(false);
        return Result.Success(State);
    }

    public void Dispose()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0)
            return;
        _settings.Changed -= OnSettingsChanged;
        _shortcut.Pressed -= OnPressed;
        _lifetime.Cancel();
        _shortcut.Dispose();
    }

    private async Task ApplyAsync(CancellationToken ct)
    {
        // The latest settings win: each run reads them after its turn has come.
        await _oneAtATime.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            if (_disposed != 0)
                return;
            var settings = _settings.Current;
            var state = settings.Island.Enabled && settings.Island.OpenShortcutEnabled ? Check(settings.Island.OpenShortcut, settings) : OpenShortcutState.Off;
            if (state == OpenShortcutState.Working)
            {
                var registered = await _shortcut.RegisterAsync(ShortcutRules.Parse(settings.Island.OpenShortcut)!, ct).ConfigureAwait(false);
                if (registered.IsFailure)
                {
                    state = registered.Error!.Code == ErrorCode.AccessDenied ? OpenShortcutState.TakenByAnotherApp : OpenShortcutState.Refused;
                    _log?.Write(new DiagnosticEvent(DiagnosticLevel.Information, "island.shortcut.unavailable", "Shell", "shortcut", registered.Error.Code));
                }
            }
            else
            {
                _shortcut.Unregister();
            }

            if (_state == state)
                return;
            _state = state;
        }
        finally
        {
            _oneAtATime.Release();
        }

        StateChanged?.Invoke();
    }

    private void OnPressed()
    {
        if (_disposed == 0)
            Pressed?.Invoke();
    }

    private void OnSettingsChanged(object? sender, SettingsChangedEventArgs e)
    {
        var translation = e.Previous.Translate.Shortcut != e.Current.Translate.Shortcut;
        if (translation || e.Previous.Island.Enabled != e.Current.Island.Enabled || e.Previous.Island.OpenShortcutEnabled != e.Current.Island.OpenShortcutEnabled || e.Previous.Island.OpenShortcut != e.Current.Island.OpenShortcut)
            _ = FollowAsync(translation ? TranslationSettleTime : TimeSpan.Zero);
    }

    private async Task FollowAsync(TimeSpan delay)
    {
        try
        {
            if (delay > TimeSpan.Zero)
            {
                await ReleaseIfInTheWayAsync().ConfigureAwait(false);
                await Task.Delay(delay, _time, _lifetime.Token).ConfigureAwait(false);
            }

            await ApplyAsync(_lifetime.Token).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is OperationCanceledException or ObjectDisposedException)
        {
            // Lunar is closing.
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            _log?.Write(new DiagnosticEvent(DiagnosticLevel.Warning, "island.shortcut.failed", "Shell", "shortcut", ErrorCode.Unexpected, ExceptionType: ex.GetType()));
        }
    }

    // Translation just took these keys (for example by a restored settings file): let go at once, so it can have them.
    private async Task ReleaseIfInTheWayAsync()
    {
        var settings = _settings.Current;
        if (Check(settings.Island.OpenShortcut, settings) == OpenShortcutState.UsedByTranslation)
            await ApplyAsync(_lifetime.Token).ConfigureAwait(false);
    }
}
