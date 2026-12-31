using Lunar.Application.Shell;
using Lunar.Application.Shell.Models;
using Xunit;

namespace Lunar.Application.Tests.Shell;

/// <summary>Guards from several sources (ADR-0030, BE-53).</summary>
public sealed class IslandGuardSetTests
{
    private readonly List<IslandGuards> _applied = [];
    private readonly IslandGuardSet _set;

    public IslandGuardSetTests() => _set = new IslandGuardSet(_applied.Add);

    [Fact]
    public void OneSourceClearingItsGuardNeverClearsAnothers()
    {
        var converter = _set.AddSource();
        var recorder = _set.AddSource();
        converter.Set(new IslandGuards { DialogOpen = true });
        recorder.Set(new IslandGuards { DialogOpen = true });

        converter.Set(IslandGuards.None);
        Assert.True(_set.Current.DialogOpen);

        recorder.Set(IslandGuards.None);
        Assert.Equal(IslandGuards.None, _set.Current);
    }

    [Fact]
    public void TheIslandSeesEveryConditionOfEverySource()
    {
        _set.AddSource().Set(new IslandGuards { DialogOpen = true, DragActive = true });
        _set.AddSource().Set(new IslandGuards { FocusInside = true });
        _set.AddSource().Set(new IslandGuards { ConfirmationPending = true });

        Assert.Equal(new IslandGuards { DialogOpen = true, DragActive = true, FocusInside = true, ConfirmationPending = true }, _set.Current);
        Assert.Equal(_set.Current, _applied[^1]);
    }

    [Fact]
    public void ADisposedSourceTakesItsGuardsAwayForGood()
    {
        var focus = _set.AddSource();
        var converter = _set.AddSource();
        focus.Set(new IslandGuards { FocusInside = true });
        converter.Set(new IslandGuards { DragActive = true });

        focus.Dispose();
        focus.Dispose();
        focus.Set(new IslandGuards { FocusInside = true });

        Assert.Equal(new IslandGuards { DragActive = true }, _set.Current);
    }

    [Fact]
    public void OnlyARealChangeIsApplied()
    {
        var a = _set.AddSource();
        var b = _set.AddSource();
        a.Set(IslandGuards.None);
        a.Set(new IslandGuards { FocusInside = true });
        b.Set(new IslandGuards { FocusInside = true });
        a.Set(IslandGuards.None);

        Assert.Equal([new IslandGuards { FocusInside = true }], _applied);
    }

    [Fact]
    public void EveryGuardSurvivesTheUnionInBothDirections()
    {
        foreach (var property in typeof(IslandGuards).GetProperties().Where(p => p.CanWrite))
        {
            var one = new IslandGuards();
            property.SetValue(one, true); // a guard added later and forgotten in Union fails here

            Assert.Equal(one, one.Union(IslandGuards.None));
            Assert.Equal(one, IslandGuards.None.Union(one));
        }
    }
}
