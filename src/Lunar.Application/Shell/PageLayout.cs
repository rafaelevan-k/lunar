using Lunar.Application.Shell.Models;

namespace Lunar.Application.Shell;

/// <summary>
/// The order of the island's pages and which of them are hidden (ADR-0041). Immutable and always usable: every page is listed exactly once and at
/// least one is visible. It is stored as page names separated by commas, so the settings stay comparable values. Pure.
/// </summary>
public sealed class PageLayout
{
    private static readonly IslandPage[] Default = Enum.GetValues<IslandPage>();
    private readonly IslandPage[] _all;
    private readonly HashSet<IslandPage> _hidden;

    private PageLayout(IEnumerable<IslandPage> all, IEnumerable<IslandPage> hidden)
    {
        _all = [.. all.Concat(Default).Distinct()];
        _hidden = [.. hidden];
        if (_hidden.Count >= _all.Length)
            _hidden.Clear();
        Visible = [.. _all.Where(page => !_hidden.Contains(page))];
    }

    /// <summary>Every page, in the user's order.</summary>
    public IReadOnlyList<IslandPage> All => _all;

    /// <summary>The pages that are shown, in the user's order. Never empty.</summary>
    public IReadOnlyList<IslandPage> Visible { get; }

    /// <summary>The order as it is stored, or null for the default order.</summary>
    public string? Order => _all.SequenceEqual(Default) ? null : string.Join(',', _all);

    /// <summary>The hidden pages as they are stored, or null when none is hidden.</summary>
    public string? Hidden => _hidden.Count == 0 ? null : string.Join(',', _all.Where(_hidden.Contains));

    /// <summary>Reads what is stored. Unknown and repeated names are dropped, missing pages are added at the end, and hiding every page hides none.</summary>
    public static PageLayout Parse(string? order, string? hidden) => new(Names(order), Names(hidden));

    public bool IsVisible(IslandPage page) => !_hidden.Contains(page);

    /// <summary>The page moved one place up (-1) or down (1). The same layout when it is already at that end.</summary>
    public PageLayout Move(IslandPage page, int by)
    {
        var from = Array.IndexOf(_all, page);
        var to = from + Math.Sign(by);
        if (from < 0 || to < 0 || to >= _all.Length || to == from)
            return this;
        var all = (IslandPage[])_all.Clone();
        (all[from], all[to]) = (all[to], all[from]);
        return new PageLayout(all, _hidden);
    }

    /// <summary>The page shown or hidden. The same layout when it is the last visible page.</summary>
    public PageLayout Show(IslandPage page, bool visible)
    {
        if (visible == IsVisible(page) || (!visible && Visible.Count == 1))
            return this;
        return new PageLayout(_all, visible ? _hidden.Where(other => other != page) : _hidden.Append(page));
    }

    private static IEnumerable<IslandPage> Names(string? text) => (text ?? "")
        .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
        .Where(name => char.IsAsciiLetter(name[0]) && Enum.TryParse<IslandPage>(name, ignoreCase: true, out var page) && Enum.IsDefined(page))
        .Select(name => Enum.Parse<IslandPage>(name, ignoreCase: true))
        .Distinct();
}
