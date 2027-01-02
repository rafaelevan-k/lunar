using Lunar.Application.Abstractions.Diagnostics;
using Lunar.Application.Settings;
using Lunar.Domain.Shared;

namespace Lunar.Desktop.Shell;

/// <summary>The island from being switched on to being switched off. Made and used on the UI thread.</summary>
internal interface IIslandRun : IAsyncDisposable
{
    /// <summary>Reads what the island shows; call once, after it was made.</summary>
    Task InitializeAsync();

    /// <summary>
    /// The island leaves the screen, and what must not be lost is saved or put back as it was: the open note, a recording, Do Not Disturb. Never fails, takes a
    /// bounded time, and never comes back to the UI thread, so it may be waited for there.
    /// </summary>
    Task LetGoAsync();
}

/// <summary>
/// Makes the island when it is switched on and lets go of all of it when it is switched off (ADR-0049, FE-79), one change after the other. While it is off
/// there is no island at all. UI thread only.
/// </summary>
/// <param name="repair">Called instead at a start without the island: what an unexpected stop left behind is put back all the same.</param>
/// <param name="gone">Called when nothing of the island is left.</param>
internal sealed class IslandSwitch<TIsland>(SettingsService settings, Func<TIsland> create, Func<Task> repair, Action<Action> post, IDiagnosticLog? log = null,
    Action? gone = null)
    where TIsland : class, IIslandRun
{
    private readonly SemaphoreSlim _steps = new(1, 1);
    private TIsland? _leaving;
    private Task _letGo = Task.CompletedTask;
    private bool _started;
    private bool _closed;

    /// <summary>The island, or null while it is off.</summary>
    public TIsland? Current { get; private set; }

    /// <summary><see cref="Current"/> changed.</summary>
    public event Action? Switched;

    /// <summary>The last change of the switch has been carried out; for tests.</summary>
    internal Task Settled { get; private set; } = Task.CompletedTask;

    /// <summary>Shows the island, when it is on, before it returns. Call once.</summary>
    public void Start()
    {
        if (_started)
            return;
        _started = true;
        settings.Changed += OnSettingsChanged;
        if (settings.Current.Island.Enabled)
            Current = create();
    }

    /// <summary>After <see cref="Start"/>, once everything around the island is there too.</summary>
    public Task InitializeAsync() => Current?.InitializeAsync() ?? repair();

    /// <summary>Lunar closes: as <see cref="IIslandRun.LetGoAsync"/>, also for an island that was just being switched off.</summary>
    public Task LetGoForExitAsync()
    {
        _closed = true;
        settings.Changed -= OnSettingsChanged;
        return Current is { } island ? Task.WhenAll(_letGo, island.LetGoAsync()) : _letGo;
    }

    /// <summary>The rest of <see cref="LetGoForExitAsync"/>. What needs the UI thread is done when this returns.</summary>
    public async Task CloseForExitAsync()
    {
        var open = new[] { _leaving, Current }.OfType<TIsland>().Select(island => island.DisposeAsync().AsTask()).ToArray();
        _leaving = null;
        Current = null;
        await Task.WhenAll(open).ConfigureAwait(false);
    }

    private void OnSettingsChanged(object? sender, SettingsChangedEventArgs e)
    {
        if (e.Previous.Island.Enabled != e.Current.Island.Enabled)
            post(() => Settled = SwitchAsync());
    }

    // What counts is the setting at the time.
    private async Task SwitchAsync()
    {
        await _steps.WaitAsync();
        try
        {
            if (_closed || settings.Current.Island.Enabled == Current is not null)
                return;
            if (Current is null)
                TurnOn();
            else
                await TurnOffAsync(Current);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            Failed("Switch", ex);
        }
        finally
        {
            _steps.Release();
        }
    }

    private void TurnOn()
    {
        var island = Current = create();
        Switched?.Invoke();
        Log("island.on", "TurnOn");
        _ = FillAsync(island);
    }

    private async Task FillAsync(TIsland island)
    {
        try
        {
            await island.InitializeAsync();
        }
        catch (OperationCanceledException)
        {
            // switched off again meanwhile
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            Failed("Initialize", ex);
        }
    }

    private async Task TurnOffAsync(TIsland island)
    {
        _leaving = island;
        Current = null;
        _letGo = island.LetGoAsync();
        Switched?.Invoke();
        await _letGo;
        if (_closed)
            return; // whoever closes Lunar has taken over
        _leaving = null;
        await island.DisposeAsync();
        Log("island.off", "TurnOff");
        gone?.Invoke();
    }

    private void Log(string id, string operation) => log?.Write(new DiagnosticEvent(DiagnosticLevel.Information, id, "Shell", operation));

    private void Failed(string operation, Exception ex) =>
        log?.Write(new DiagnosticEvent(DiagnosticLevel.Error, "island.switch.failed", "Shell", operation, ErrorCode.Unexpected, ExceptionType: ex.GetType()));
}
