using Lunar.Application.Abstractions.Shell;
using Lunar.Application.Shell.Models;
using Lunar.Domain.Shared;

namespace Lunar.Application.Shell;

/// <summary>
/// The displays for every part of Lunar (ADR-0049, FE-79): one listener, and only while a part follows <see cref="DisplaysChanged"/>. A part subscribes, calls
/// <see cref="Start"/> as often as it likes, and lets go; when the last one has let go nothing listens. Callable from any thread.
/// </summary>
public sealed class SharedWindowEnvironment(Func<IWindowEnvironment> create) : IWindowEnvironment
{
    private readonly IWindowEnvironment _ask = create();
    private readonly SharedWatch<IWindowEnvironment> _watch = new(create, (source, told) => source.DisplaysChanged += told, source => source.Start());

    public event Action? DisplaysChanged
    {
        add => _watch.Add(value);
        remove => _watch.Remove(value);
    }

    /// <summary>Something listens to Windows right now.</summary>
    public bool IsListening => _watch.IsListening;

    public Result Start() => _watch.Start();

    public Result<IReadOnlyList<DisplayInfo>> GetDisplays() => _ask.GetDisplays();

    public void Dispose()
    {
        _watch.Dispose();
        _ask.Dispose();
    }
}

/// <summary>Whether an app fills a display, shared like <see cref="SharedWindowEnvironment"/>.</summary>
public sealed class SharedFullscreenMonitor(Func<IFullscreenMonitor> create) : IFullscreenMonitor
{
    private readonly IFullscreenMonitor _ask = create();
    private readonly SharedWatch<IFullscreenMonitor> _watch = new(create, (source, told) => source.Changed += told, source => source.Start());

    public event Action? Changed
    {
        add => _watch.Add(value);
        remove => _watch.Remove(value);
    }

    /// <summary>Something listens to Windows right now.</summary>
    public bool IsListening => _watch.IsListening;

    public Result Start() => _watch.Start();

    public Result<bool> IsFullscreen(string displayId) => _ask.IsFullscreen(displayId);

    public void Dispose()
    {
        _watch.Dispose();
        _ask.Dispose();
    }
}

/// <summary>One source for many followers: it starts when one of them asks and is closed when the last one has gone.</summary>
internal sealed class SharedWatch<T>(Func<T> create, Action<T, Action> follow, Func<T, Result> start) : IDisposable
    where T : class, IDisposable
{
    private readonly Lock _gate = new();
    private Action? _followers;
    private T? _source;
    private bool _disposed;

    public bool IsListening
    {
        get
        {
            lock (_gate)
                return _source is not null;
        }
    }

    public void Add(Action? follower)
    {
        lock (_gate)
            _followers += follower;
    }

    public void Remove(Action? follower)
    {
        T? last = null;
        lock (_gate)
        {
            _followers -= follower;
            if (_followers is null)
            {
                last = _source;
                _source = null;
            }
        }

        last?.Dispose();
    }

    public Result Start()
    {
        lock (_gate)
        {
            if (_disposed)
                return Result.Failure(new OperationError(ErrorCode.InvalidInput, "Lunar is closing."));
            if (_source is not null || _followers is null)
                return Result.Success();

            var source = create();
            follow(source, () => Tell(source));
            var started = start(source);
            if (started.IsFailure)
                source.Dispose();
            else
                _source = source;
            return started;
        }
    }

    public void Dispose()
    {
        T? last;
        lock (_gate)
        {
            if (_disposed)
                return;
            _disposed = true;
            last = _source;
            _source = null;
        }

        last?.Dispose();
    }

    // A source that was let go meanwhile has nothing to say any more. Each follower is told, whatever another one does.
    private void Tell(T source)
    {
        Action? followers;
        lock (_gate)
            followers = ReferenceEquals(_source, source) ? _followers : null;
        if (followers is null)
            return;

        List<Exception>? failed = null;
        foreach (var follower in followers.GetInvocationList().Cast<Action>())
        {
            try
            {
                follower();
            }
            catch (Exception ex) when (ex is not OutOfMemoryException)
            {
                (failed ??= []).Add(ex);
            }
        }

        if (failed is not null)
            throw new AggregateException(failed); // the source logs it and goes on
    }
}
