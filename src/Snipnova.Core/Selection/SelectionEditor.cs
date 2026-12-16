using Snipnova.Core.Geometry;

namespace Snipnova.Core.Selection;

public enum SelectionHandle
{
    None,
    Move,
    North,
    South,
    East,
    West,
    NorthEast,
    NorthWest,
    SouthEast,
    SouthWest,
}

/// <summary>
/// Holds the rectangle selection of a capture session and implements creating, moving and resizing it.
/// All coordinates are frame pixels; the selection is always kept inside <see cref="Bounds"/>.
/// </summary>
public sealed class SelectionEditor(ScreenRect bounds)
{
    private ScreenRect _origin;
    private ScreenPoint _anchor;
    private SelectionHandle _active;
    private bool _creating;

    public ScreenRect Bounds { get; } = bounds;
    public ScreenRect Selection { get; private set; }
    public bool HasSelection => !Selection.IsEmpty;
    public bool IsDragging => _creating || _active != SelectionHandle.None;

    public SelectionHandle HitTest(ScreenPoint p, int tolerance)
    {
        if (!HasSelection) return SelectionHandle.None;
        var s = Selection;
        if (p.X < s.X - tolerance || p.X > s.Right + tolerance || p.Y < s.Y - tolerance || p.Y > s.Bottom + tolerance)
            return SelectionHandle.None;

        // Small selections keep a grabbable centre: the edge zone never exceeds a third of the side.
        var tx = Math.Min(tolerance, Math.Max(1, s.Width / 3));
        var ty = Math.Min(tolerance, Math.Max(1, s.Height / 3));
        var west = p.X <= s.X + tx;
        var east = p.X >= s.Right - tx;
        var north = p.Y <= s.Y + ty;
        var south = p.Y >= s.Bottom - ty;

        return (north, south, west, east) switch
        {
            (true, _, true, _) => SelectionHandle.NorthWest,
            (true, _, _, true) => SelectionHandle.NorthEast,
            (_, true, true, _) => SelectionHandle.SouthWest,
            (_, true, _, true) => SelectionHandle.SouthEast,
            (true, _, _, _) => SelectionHandle.North,
            (_, true, _, _) => SelectionHandle.South,
            (_, _, true, _) => SelectionHandle.West,
            (_, _, _, true) => SelectionHandle.East,
            _ => SelectionHandle.Move,
        };
    }

    public void BeginCreate(ScreenPoint p)
    {
        _anchor = Clamp(p);
        _creating = true;
        _active = SelectionHandle.None;
        Selection = ScreenRect.Empty;
    }

    public void BeginDrag(SelectionHandle handle, ScreenPoint p)
    {
        if (handle == SelectionHandle.None || !HasSelection) return;
        _creating = false;
        _active = handle;
        _anchor = p;
        _origin = Selection;
    }

    public void Update(ScreenPoint p)
    {
        if (_creating)
        {
            // The pixel under the pointer is part of the selection, hence the inclusive end point.
            var c = Clamp(p);
            Selection = ScreenRect.FromEdges(
                Math.Min(_anchor.X, c.X), Math.Min(_anchor.Y, c.Y),
                Math.Max(_anchor.X, c.X) + 1, Math.Max(_anchor.Y, c.Y) + 1).Intersect(Bounds);
            return;
        }

        if (_active == SelectionHandle.None) return;
        var dx = p.X - _anchor.X;
        var dy = p.Y - _anchor.Y;
        if (_active == SelectionHandle.Move)
        {
            Selection = _origin.Offset(dx, dy).MoveInside(Bounds);
            return;
        }

        int left = _origin.X, top = _origin.Y, right = _origin.Right, bottom = _origin.Bottom;
        if (_active is SelectionHandle.West or SelectionHandle.NorthWest or SelectionHandle.SouthWest) left += dx;
        if (_active is SelectionHandle.East or SelectionHandle.NorthEast or SelectionHandle.SouthEast) right += dx;
        if (_active is SelectionHandle.North or SelectionHandle.NorthWest or SelectionHandle.NorthEast) top += dy;
        if (_active is SelectionHandle.South or SelectionHandle.SouthWest or SelectionHandle.SouthEast) bottom += dy;
        var resized = ScreenRect.FromEdges(left, top, right, bottom).Intersect(Bounds);
        if (!resized.IsEmpty) Selection = resized;
    }

    public void End()
    {
        _creating = false;
        _active = SelectionHandle.None;
    }

    public void Set(ScreenRect selection) => Selection = selection.Intersect(Bounds);

    public void Clear()
    {
        End();
        Selection = ScreenRect.Empty;
    }

    /// <summary>Moves the selection by whole pixels (keyboard arrows).</summary>
    public void Nudge(int dx, int dy)
    {
        if (HasSelection) Selection = Selection.Offset(dx, dy).MoveInside(Bounds);
    }

    /// <summary>Grows or shrinks the selection from its bottom-right corner (Shift + arrows).</summary>
    public void Resize(int dw, int dh)
    {
        if (!HasSelection) return;
        var s = Selection;
        var resized = new ScreenRect(s.X, s.Y, Math.Max(1, s.Width + dw), Math.Max(1, s.Height + dh)).Intersect(Bounds);
        if (!resized.IsEmpty) Selection = resized;
    }

    private ScreenPoint Clamp(ScreenPoint p) => new(
        Math.Clamp(p.X, Bounds.X, Math.Max(Bounds.X, Bounds.Right - 1)),
        Math.Clamp(p.Y, Bounds.Y, Math.Max(Bounds.Y, Bounds.Bottom - 1)));
}
