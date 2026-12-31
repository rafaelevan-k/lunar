using Lunar.Application.Shell.Models;

namespace Lunar.Application.Shell;

/// <summary>
/// Combines the guards of several independent sources (ADR-0030): the island sees every condition that at least one
/// source reports, so a source that clears its own guard never clears another's. Not thread-safe: use it from the
/// thread that owns the island, normally the UI thread.
/// </summary>
public sealed class IslandGuardSet
{
    private readonly Action<IslandGuards> _apply;
    private readonly List<Source> _sources = [];

    /// <param name="apply">Receives the combined guards each time they change.</param>
    public IslandGuardSet(Action<IslandGuards> apply) => _apply = apply ?? throw new ArgumentNullException(nameof(apply));

    /// <summary>What all sources report together.</summary>
    public IslandGuards Current { get; private set; } = IslandGuards.None;

    /// <summary>Adds a source that reports nothing yet. Dispose it to take its guards away for good.</summary>
    public Source AddSource()
    {
        var source = new Source(this);
        _sources.Add(source);
        return source;
    }

    private void Update()
    {
        var combined = _sources.Aggregate(IslandGuards.None, (all, source) => all.Union(source.Guards));
        if (combined == Current)
            return;

        Current = combined;
        _apply(combined);
    }

    /// <summary>One reporter of guards, for example the Converter page or the keyboard focus.</summary>
    public sealed class Source : IDisposable
    {
        private readonly IslandGuardSet _owner;
        private bool _disposed;

        internal Source(IslandGuardSet owner) => _owner = owner;

        internal IslandGuards Guards { get; private set; } = IslandGuards.None;

        /// <summary>Replaces what this source reports. Does nothing after <see cref="Dispose"/>.</summary>
        public void Set(IslandGuards guards)
        {
            ArgumentNullException.ThrowIfNull(guards);
            if (_disposed)
                return;

            Guards = guards;
            _owner.Update();
        }

        public void Dispose()
        {
            if (_disposed)
                return;

            _disposed = true;
            _owner._sources.Remove(this);
            _owner.Update();
        }
    }
}
