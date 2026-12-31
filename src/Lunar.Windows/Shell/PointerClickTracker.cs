using Lunar.Application.Shell.Models;

namespace Lunar.Windows.Shell;

/// <summary>The fields of one Raw Input mouse report that matter here (<c>RAWMOUSE</c>).</summary>
internal readonly record struct RawMouseReport(ushort Flags, ushort Buttons, int LastX, int LastY);

/// <summary>What the tracker must ask Windows at the moment of a press or release.</summary>
internal interface IPointerSurroundings
{
    /// <summary>The primary display, or the whole desktop across all displays.</summary>
    PixelRect Screen(bool wholeDesktop);

    /// <summary>True when the topmost window at the point belongs to this process.</summary>
    bool IsOwnWindow(PixelPoint point);

    /// <summary>The Windows drag threshold at the scaling of the display under the point.</summary>
    (int X, int Y) DragThreshold(PixelPoint point);
}

/// <summary>
/// Joins the press and release of each button into a <see cref="PointerClick"/>. Movement and the wheel are discarded.
/// Used from one thread.
/// </summary>
internal sealed class PointerClickTracker
{
    internal const ushort MoveAbsolute = 0x01;
    internal const ushort VirtualDesktop = 0x02;

    /// <summary>Highest value of an absolute Raw Input coordinate.</summary>
    internal const int AbsoluteRange = 65535;

    // RI_MOUSE_*_BUTTON_DOWN and _UP: left, right, middle. The side buttons go back and forward, they do not click.
    private static readonly (ushort Down, ushort Up)[] Buttons = [(0x01, 0x02), (0x04, 0x08), (0x10, 0x20)];
    private const ushort AnyButton = 0x3F;

    private readonly IPointerSurroundings _surroundings;
    private readonly (PixelPoint Point, bool Own)?[] _pressed = new (PixelPoint, bool)?[Buttons.Length];

    public PointerClickTracker(IPointerSurroundings surroundings) => _surroundings = surroundings;

    /// <param name="cursor">Where the pointer was when Windows posted the report.</param>
    /// <param name="clicked">Called for every button that was pressed earlier and is released by this report.</param>
    public void Read(in RawMouseReport report, PixelPoint cursor, Action<PointerClick> clicked)
    {
        if ((report.Buttons & AnyButton) == 0)
            return;

        var point = Locate(report, cursor);
        bool? own = null;
        for (var i = 0; i < Buttons.Length; i++)
        {
            if ((report.Buttons & Buttons[i].Down) != 0)
                _pressed[i] = (point, own ??= _surroundings.IsOwnWindow(point));

            if ((report.Buttons & Buttons[i].Up) == 0 || _pressed[i] is not { } press)
                continue;

            _pressed[i] = null;
            var threshold = _surroundings.DragThreshold(press.Point);
            clicked(new PointerClick(press.Point, point, press.Own || (own ??= _surroundings.IsOwnWindow(point)), threshold.X, threshold.Y));
        }
    }

    /// <summary>
    /// A mouse report carries movement only, so the cursor position counts. A touch report carries its own position, and
    /// at the press the cursor is still where it was before the finger came down (BE-53 proof).
    /// </summary>
    private PixelPoint Locate(in RawMouseReport report, PixelPoint cursor)
    {
        if ((report.Flags & MoveAbsolute) == 0)
            return cursor;

        var screen = _surroundings.Screen((report.Flags & VirtualDesktop) != 0);
        return new PixelPoint(screen.X + Scale(report.LastX, screen.Width), screen.Y + Scale(report.LastY, screen.Height));
    }

    private static int Scale(int value, int size) => (int)Math.Round((double)value * size / AbsoluteRange, MidpointRounding.AwayFromZero);
}
