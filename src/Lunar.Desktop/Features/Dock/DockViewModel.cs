using System.Collections.ObjectModel;
using System.ComponentModel;
using Lunar.Application.Abstractions.Diagnostics;
using Lunar.Application.Abstractions.Shell;
using Lunar.Application.Dock;
using Lunar.Application.Settings;
using Lunar.Desktop.Resources;
using Lunar.Domain.Shared;

namespace Lunar.Desktop.Features.Dock;

/// <summary>
/// What the dock shows and does: Start, the pinned apps, the open apps and, when there are too many, a place that holds the rest (FE-72). Nothing is
/// followed before <see cref="Start"/> or after <see cref="Dispose"/>. UI thread only.
/// </summary>
internal sealed class DockViewModel : INotifyPropertyChanged, IDisposable
{
    private static readonly TimeSpan ProblemTime = TimeSpan.FromSeconds(6);

    private readonly SettingsService _settings;
    private readonly IAppWindows _windows;
    private readonly IAppCatalog _catalog;
    private readonly Action<Action> _post;
    private readonly IDiagnosticLog? _log;
    private readonly CancellationTokenSource _lifetime = new();
    private readonly Dictionary<string, AppPlace> _apps = new(StringComparer.OrdinalIgnoreCase);
    private readonly StartPlace _start;
    private readonly MorePlace _more;
    private IReadOnlyList<DockApp> _row = [];
    private IReadOnlyList<AppPlace> _hidden = [];
    private int _capacity = 30;
    private IReadOnlyList<string>? _preview;
    private bool _reading;
    private bool _again;
    private bool _started;
    private bool _disposed;
    private int _problems;

    /// <param name="post">Runs work on the UI thread.</param>
    public DockViewModel(SettingsService settings, IAppWindows windows, IAppCatalog catalog, IShellPanels panels, Action<Action> post, IDiagnosticLog? log = null)
    {
        ArgumentNullException.ThrowIfNull(settings);
        ArgumentNullException.ThrowIfNull(windows);
        ArgumentNullException.ThrowIfNull(catalog);
        ArgumentNullException.ThrowIfNull(panels);
        ArgumentNullException.ThrowIfNull(post);
        _settings = settings;
        _windows = windows;
        _catalog = catalog;
        _post = post;
        _log = log;
        _start = new StartPlace(() => Task.Run(panels.OpenStart)); // a failure is logged by the adapter
        _more = new MorePlace(() => MoreWanted?.Invoke());
        Places.Add(_start);
    }

    public event PropertyChangedEventHandler? PropertyChanged;

    /// <summary>The user asked for the apps that have no room: show <see cref="Hidden"/>.</summary>
    public event Action? MoreWanted;

    /// <summary>The places from left to right.</summary>
    public ObservableCollection<DockPlace> Places { get; } = [];

    /// <summary>The apps that have no room.</summary>
    public IReadOnlyList<AppPlace> Hidden => _hidden;

    /// <summary>How many places the display has room for.</summary>
    public int Capacity
    {
        get => _capacity;
        set
        {
            if (_capacity == value)
                return;
            _capacity = value;
            Arrange();
        }
    }

    /// <summary>Why the last click did nothing; null again after some seconds.</summary>
    public string? Problem { get; private set; }

    public bool HasProblem => Problem is not null;

    /// <summary>What was asked last has been read and shown; for tests.</summary>
    internal Task Settled { get; private set; } = Task.CompletedTask;

    public void Start()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (_started)
            return;
        _started = true;
        _windows.Changed += OnWindowsChanged;
        _settings.Changed += OnSettingsChanged;
        _windows.Start(); // a failure is logged by the adapter; the pinned apps are shown anyway
        Refresh();
    }

    public void Dispose()
    {
        if (_disposed)
            return;
        _disposed = true;
        _windows.Changed -= OnWindowsChanged;
        _settings.Changed -= OnSettingsChanged;
        _lifetime.Cancel();
        if (_started)
            _ = Task.Run(_windows.Stop);
        _lifetime.Dispose();
    }

    /// <summary>The user has to choose one of the windows of this app.</summary>
    public event Action<AppPlace>? ChoiceWanted;

    /// <summary>A click on an app: opens it, brings it forward, minimises it, or asks for the window when it has several.</summary>
    public void Click(AppPlace place)
    {
        ArgumentNullException.ThrowIfNull(place);
        var app = place.App;
        switch (DockRow.ClickOn(app))
        {
            case DockClick.Open:
                Open(place);
                break;
            case DockClick.Minimize:
                Do(() => _windows.Minimize(app.Windows[0].Id));
                break;
            case DockClick.BringForward:
                BringForward(app.Windows[0]);
                break;
            default:
                ChoiceWanted?.Invoke(place);
                break;
        }
    }

    public void Open(AppPlace place)
    {
        ArgumentNullException.ThrowIfNull(place);
        Do(() => _catalog.Open(place.Key), Strings.Get("Dock.ProblemOpen"));
    }

    public void BringForward(AppWindow window)
    {
        ArgumentNullException.ThrowIfNull(window);
        Do(() => _windows.BringForward(window.Id));
    }

    /// <summary>Keeps the app in the dock while it is closed, or no longer does.</summary>
    public void TogglePin(AppPlace place)
    {
        ArgumentNullException.ThrowIfNull(place);
        _ = ChangePinsAsync(pins => pins.Contains(place.Key) ? pins.Remove(place.Key) : pins.Add(place.Key));
    }

    /// <summary>Asks the app to close its windows, as their own crosses do. An app that asks the user first, or stays, stays.</summary>
    public void Close(AppPlace place)
    {
        ArgumentNullException.ThrowIfNull(place);
        foreach (var window in place.App.Windows)
            Do(() => _windows.Close(window.Id));
    }

    /// <summary>Whether <see cref="MoveBy"/> changes anything.</summary>
    public bool CanMoveBy(AppPlace place, int by)
    {
        ArgumentNullException.ThrowIfNull(place);
        var pins = DockPins.Parse(_settings.Current.Dock.Pins);
        return !ReferenceEquals(pins.Move(place.Key, IndexIn(pins, place.Key) + by), pins);
    }

    /// <summary>Moves a pinned app by that many places.</summary>
    public void MoveBy(AppPlace place, int by)
    {
        ArgumentNullException.ThrowIfNull(place);
        _ = ChangePinsAsync(pins => pins.Move(place.Key, IndexIn(pins, place.Key) + by));
    }

    /// <summary>
    /// The user drags this app to the place <paramref name="index"/>, counted without Start. Only shown until <see cref="Drop"/>. Among the pinned apps it
    /// takes its place, and an open app becomes pinned there; further right an open app stays one.
    /// </summary>
    public void DragTo(AppPlace place, int index)
    {
        ArgumentNullException.ThrowIfNull(place);
        var pins = DockPins.Parse(_settings.Current.Dock.Pins);
        var others = pins.Keys.Where(key => !string.Equals(key, place.Key, StringComparison.OrdinalIgnoreCase)).ToList();
        if (pins.Contains(place.Key) || index < others.Count)
            others.Insert(Math.Clamp(index, 0, others.Count), place.Key);
        _preview = others;
        Arrange();
    }

    /// <summary>The dragged app stays where it is now.</summary>
    public void Drop()
    {
        if (_preview is not { } wanted)
            return;
        _ = SaveAsync();

        async Task SaveAsync()
        {
            await ChangePinsAsync(_ => DockPins.From(wanted));
            _post(() =>
            {
                if (_preview != wanted)
                    return;
                _preview = null;
                Refresh();
            });
        }
    }

    /// <summary>The dragged app goes back.</summary>
    public void CancelDrag()
    {
        _preview = null;
        Arrange();
    }

    private static int IndexIn(DockPins pins, string key) => pins.Keys.ToList().FindIndex(other => string.Equals(other, key, StringComparison.OrdinalIgnoreCase));

    private async Task ChangePinsAsync(Func<DockPins, DockPins> change)
    {
        try
        {
            var saved = await _settings.UpdateAsync(s => s with { Dock = s.Dock with { Pins = change(DockPins.Parse(s.Dock.Pins)).Text } }, _lifetime.Token);
            if (saved.IsFailure && !saved.IsCancelled)
                _post(() => Say(Strings.Get("Dock.ProblemSave")));
        }
        catch (Exception ex) when (ex is OperationCanceledException or ObjectDisposedException)
        {
            // the dock was turned off
        }
    }

    // Windows is asked off the UI thread; an app that hangs must not stop the dock.
    private void Do(Func<Result> work, string? otherwise = null) => _ = Task.Run(() =>
    {
        if (work() is { IsFailure: true } failed)
            _post(() => Say(failed.Error!.Code == ErrorCode.AccessDenied ? Strings.Get("Dock.ProblemAdministrator") : otherwise ?? Strings.Get("Dock.ProblemWindow")));
    });

    private void Say(string text)
    {
        if (_disposed)
            return;
        Problem = text;
        var mine = ++_problems;
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(null));
        _ = Task.Delay(ProblemTime).ContinueWith(_ => _post(() =>
        {
            if (mine != _problems || _disposed)
                return;
            Problem = null;
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(null));
        }), TaskScheduler.Default);
    }

    private void OnWindowsChanged() => _post(Refresh);

    private void OnSettingsChanged(object? sender, SettingsChangedEventArgs e)
    {
        if (e.Previous.Dock.Pins != e.Current.Dock.Pins)
            _post(Refresh);
    }

    // One reading at a time; what happens meanwhile is one more.
    private void Refresh()
    {
        if (_disposed)
            return;
        if (_reading)
        {
            _again = true;
            return;
        }

        _reading = true;
        Settled = ReadAsync();
    }

    private async Task ReadAsync()
    {
        try
        {
            do
            {
                _again = false;
                var windows = await Task.Run(_windows.Read);
                if (_disposed)
                    return;
                Show(windows);
            }
            while (_again);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            _log?.Write(new DiagnosticEvent(DiagnosticLevel.Error, "dock.read.failed", nameof(DockViewModel), "Read", ErrorCode.Unexpected, ExceptionType: ex.GetType()));
        }
        finally
        {
            _reading = false;
        }
    }

    private void Show(IReadOnlyList<AppWindow> windows)
    {
        _row = DockRow.Build(DockPins.Parse(_settings.Current.Dock.Pins), windows, _row);
        foreach (var gone in _apps.Keys.Except(_row.Select(app => app.Key), StringComparer.OrdinalIgnoreCase).ToList())
            _apps.Remove(gone);
        foreach (var app in _row)
        {
            if (_apps.TryGetValue(app.Key, out var place))
            {
                place.Update(app);
                continue;
            }

            _apps[app.Key] = place = new AppPlace(app, Click);
            _ = DescribeAsync(place);
        }

        Arrange();
    }

    private async Task DescribeAsync(AppPlace place)
    {
        try
        {
            var face = await Task.Run(() => _catalog.DescribeAsync(place.Key, _lifetime.Token), _lifetime.Token);
            if (!_disposed)
                place.Describe(face);
        }
        catch (Exception ex) when (ex is OperationCanceledException or ObjectDisposedException)
        {
            // the dock was turned off
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            place.Describe(null);
            _log?.Write(new DiagnosticEvent(DiagnosticLevel.Warning, "dock.describe.failed", nameof(DockViewModel), "Describe", ErrorCode.Unexpected, ExceptionType: ex.GetType()));
        }
    }

    // The places stay the same objects, so the keyboard stays where it is.
    private void Arrange()
    {
        if (_disposed)
            return;
        var row = _preview is null ? _row : DockRow.Build(DockPins.From(_preview), [.. _row.SelectMany(app => app.Windows)], _row);
        var apps = row.Select(app => _apps.GetValueOrDefault(app.Key)).OfType<AppPlace>().ToList();
        var room = Math.Max(1, _capacity - 1);
        var shown = apps.Count <= room ? apps.Count : room - 1;
        _hidden = apps.GetRange(shown, apps.Count - shown);
        List<DockPlace> wanted = [_start, .. apps.Take(shown)];
        if (_hidden.Count > 0)
            wanted.Add(_more);
        for (var i = 0; i < wanted.Count; i++)
        {
            var at = Places.IndexOf(wanted[i]);
            if (at < 0)
                Places.Insert(i, wanted[i]);
            else if (at != i)
                Places.Move(at, i);
        }

        while (Places.Count > wanted.Count)
            Places.RemoveAt(Places.Count - 1);
    }
}
