namespace Lunar.Application.Dock;

/// <summary>One window of an app. The title is for showing only: it is never kept or logged.</summary>
/// <param name="Id">Names the window while it is open. Only for the port that gave it.</param>
/// <param name="App">The app it belongs to, as <see cref="DockPins"/> names apps.</param>
public sealed record AppWindow(long Id, string App, string Title, bool IsMinimized, bool IsActive);

/// <summary>An app's name and picture.</summary>
public sealed record AppFace(string Name, AppIcon? Icon);

/// <summary>A picture with premultiplied alpha, 4 bytes a pixel (blue, green, red, alpha), rows from the top.</summary>
public sealed record AppIcon(int Width, int Height, byte[] Pixels);

/// <summary>One place in the dock.</summary>
public sealed record DockApp(string Key, bool IsPinned, IReadOnlyList<AppWindow> Windows)
{
    public bool IsOpen => Windows.Count > 0;

    public bool IsActive => Windows.Any(window => window.IsActive);
}

/// <summary>What a click on an app does.</summary>
public enum DockClick
{
    /// <summary>The app is not open.</summary>
    Open,
    BringForward,
    Minimize,

    /// <summary>It has several windows: the user chooses.</summary>
    Choose
}

/// <summary>Which apps the dock shows, and in which order. Pure.</summary>
public static class DockRow
{
    /// <summary>
    /// The pinned apps in the user's order, then the other open apps in the order they came. <paramref name="before"/> keeps those in their places, since
    /// Windows lists windows by which is in front.
    /// </summary>
    public static IReadOnlyList<DockApp> Build(DockPins pins, IReadOnlyList<AppWindow> windows, IReadOnlyList<DockApp> before)
    {
        ArgumentNullException.ThrowIfNull(pins);
        ArgumentNullException.ThrowIfNull(windows);
        ArgumentNullException.ThrowIfNull(before);
        var open = windows.GroupBy(window => window.App, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(group => group.Key, group => (IReadOnlyList<AppWindow>)[.. group.OrderBy(window => window.Id)], StringComparer.OrdinalIgnoreCase);
        List<DockApp> row = [.. pins.Keys.Select(key => new DockApp(key, true, open.GetValueOrDefault(key, [])))];
        var others = before.Where(app => !app.IsPinned).Select(app => app.Key)
            .Concat(before.Where(app => app.IsPinned).Select(app => app.Key)) // just unpinned
            .Concat(windows.Select(window => window.App))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .Where(key => open.ContainsKey(key) && !pins.Contains(key));
        row.AddRange(others.Select(key => new DockApp(key, false, open[key])));
        return row;
    }

    public static DockClick ClickOn(DockApp app)
    {
        ArgumentNullException.ThrowIfNull(app);
        return app.Windows.Count switch
        {
            0 => DockClick.Open,
            1 => app.IsActive ? DockClick.Minimize : DockClick.BringForward,
            _ => DockClick.Choose
        };
    }
}
