namespace Snipnova.Core.Editing;

public enum AnnotationHandle
{
    None,
    Body,
    NorthWest,
    North,
    NorthEast,
    East,
    SouthEast,
    South,
    SouthWest,
    West,
    Rotate,
    LineStart,
    LineEnd,
}

/// <summary>Answers "what is under the pointer" for annotations and their selection handles.</summary>
public static class AnnotationHitTestService
{
    public static readonly AnnotationHandle[] BoxHandles =
    [
        AnnotationHandle.NorthWest, AnnotationHandle.North, AnnotationHandle.NorthEast, AnnotationHandle.East,
        AnnotationHandle.SouthEast, AnnotationHandle.South, AnnotationHandle.SouthWest, AnnotationHandle.West,
    ];

    /// <summary>True when the point touches the visible part of the annotation, give or take <paramref name="tolerance"/> pixels.</summary>
    public static bool Hit(Annotation annotation, PointD point, double tolerance)
    {
        var bounds = annotation.Bounds;
        var p = annotation.Rotation == 0 ? point : point.RotateAround(bounds.Center, -annotation.Rotation);
        var reach = annotation.StrokeThickness / 2 + tolerance;
        if (!bounds.Inflate(reach).Contains(p)) return false;

        switch (annotation)
        {
            case StrokeAnnotation stroke:
                var points = stroke.Points;
                if (points.Length == 1) return points[0].DistanceTo(p) <= reach;
                for (var i = 1; i < points.Length; i++)
                    if (DistanceToSegment(p, points[i - 1], points[i]) <= reach) return true;
                return false;
            case LineAnnotation line:
                return DistanceToSegment(p, line.Start, line.End) <= reach;
            case ShapeAnnotation { IsEllipse: true } shape:
                return HitEllipse(shape, p, reach);
            case ShapeAnnotation shape:
                // An outline is only hit on its border, so what lies inside it stays reachable.
                return shape.IsFilled || !Shrink(shape.Rect, reach).Contains(p);
            default:
                return true;
        }
    }

    /// <summary>The top-most annotation under the point, or null. <paramref name="annotations"/> is ordered bottom to top.</summary>
    public static Annotation? TopmostAt(IReadOnlyList<Annotation> annotations, PointD point, double tolerance)
    {
        for (var i = annotations.Count - 1; i >= 0; i--)
            if (Hit(annotations[i], point, tolerance)) return annotations[i];
        return null;
    }

    /// <summary>The annotations a selection rectangle touches.</summary>
    public static List<Annotation> InRect(IReadOnlyList<Annotation> annotations, RectD rect)
    {
        var result = new List<Annotation>();
        for (var i = 0; i < annotations.Count; i++)
            if (annotations[i].Bounds.RotatedBounds(annotations[i].Rotation).IntersectsWith(rect)) result.Add(annotations[i]);
        return result;
    }

    /// <summary>Where a handle of the annotation is drawn. <paramref name="rotateOffset"/> is the distance of the rotation handle above the box.</summary>
    public static PointD HandlePosition(Annotation annotation, AnnotationHandle handle, double rotateOffset)
    {
        if (annotation is LineAnnotation line)
            return handle == AnnotationHandle.LineStart ? line.Start : line.End;

        var b = annotation.Bounds;
        var local = handle switch
        {
            AnnotationHandle.NorthWest => new PointD(b.X, b.Y),
            AnnotationHandle.North => new PointD(b.Center.X, b.Y),
            AnnotationHandle.NorthEast => new PointD(b.Right, b.Y),
            AnnotationHandle.East => new PointD(b.Right, b.Center.Y),
            AnnotationHandle.SouthEast => new PointD(b.Right, b.Bottom),
            AnnotationHandle.South => new PointD(b.Center.X, b.Bottom),
            AnnotationHandle.SouthWest => new PointD(b.X, b.Bottom),
            AnnotationHandle.West => new PointD(b.X, b.Center.Y),
            AnnotationHandle.Rotate => new PointD(b.Center.X, b.Y - rotateOffset),
            _ => b.Center,
        };
        return local.RotateAround(b.Center, annotation.Rotation);
    }

    /// <summary>The handle of a selected annotation under the point; <see cref="AnnotationHandle.Body"/> when only the annotation itself is hit.</summary>
    public static AnnotationHandle HandleAt(Annotation annotation, PointD point, double tolerance, double rotateOffset)
    {
        if (annotation is LineAnnotation)
        {
            if (HandlePosition(annotation, AnnotationHandle.LineEnd, 0).DistanceTo(point) <= tolerance) return AnnotationHandle.LineEnd;
            if (HandlePosition(annotation, AnnotationHandle.LineStart, 0).DistanceTo(point) <= tolerance) return AnnotationHandle.LineStart;
        }
        else
        {
            if (annotation.SupportsRotation &&
                HandlePosition(annotation, AnnotationHandle.Rotate, rotateOffset).DistanceTo(point) <= tolerance) return AnnotationHandle.Rotate;
            foreach (var handle in BoxHandles)
                if (HandlePosition(annotation, handle, 0).DistanceTo(point) <= tolerance) return handle;
        }

        // Inside the selection box counts as the body: a selected outline can be dragged by its interior.
        var b = annotation.Bounds;
        var local = annotation.Rotation == 0 ? point : point.RotateAround(b.Center, -annotation.Rotation);
        return b.Inflate(tolerance / 2).Contains(local) || Hit(annotation, point, tolerance) ? AnnotationHandle.Body : AnnotationHandle.None;
    }

    public static double DistanceToSegment(PointD p, PointD a, PointD b)
    {
        var dx = b.X - a.X;
        var dy = b.Y - a.Y;
        var lengthSquared = dx * dx + dy * dy;
        if (lengthSquared == 0) return p.DistanceTo(a);
        var t = Math.Clamp(((p.X - a.X) * dx + (p.Y - a.Y) * dy) / lengthSquared, 0, 1);
        return p.DistanceTo(new PointD(a.X + t * dx, a.Y + t * dy));
    }

    private static RectD Shrink(RectD rect, double amount) =>
        rect.Width <= amount * 2 || rect.Height <= amount * 2 ? RectD.Empty : rect.Inflate(-amount);

    private static bool HitEllipse(ShapeAnnotation shape, PointD p, double reach)
    {
        var c = shape.Rect.Center;
        var rx = shape.Rect.Width / 2;
        var ry = shape.Rect.Height / 2;
        if (!Inside(rx + reach, ry + reach)) return false;
        return shape.IsFilled || rx <= reach || ry <= reach || !Inside(rx - reach, ry - reach);

        bool Inside(double a, double b)
        {
            if (a <= 0 || b <= 0) return false;
            var nx = (p.X - c.X) / a;
            var ny = (p.Y - c.Y) / b;
            return nx * nx + ny * ny <= 1;
        }
    }
}

/// <summary>Resizing and rotating annotations by their handles.</summary>
public static class AnnotationTransforms
{
    public const double RotationSnap = 15;

    /// <summary>
    /// Returns <paramref name="original"/> resized by dragging <paramref name="handle"/> to <paramref name="pointer"/>.
    /// The side opposite the handle stays where it is, also for rotated annotations.
    /// </summary>
    public static Annotation Resize(Annotation original, AnnotationHandle handle, PointD pointer, bool keepAspect, bool fromCenter)
    {
        if (original is LineAnnotation line)
        {
            return handle switch
            {
                AnnotationHandle.LineStart => line with { Start = keepAspect ? DrawingToolController.SnapAngle(line.End, pointer) : pointer },
                AnnotationHandle.LineEnd => line with { End = keepAspect ? DrawingToolController.SnapAngle(line.Start, pointer) : pointer },
                _ => line,
            };
        }

        var old = original.Bounds;
        var center = old.Center;
        var p = original.Rotation == 0 ? pointer : pointer.RotateAround(center, -original.Rotation);

        double left = old.X, top = old.Y, right = old.Right, bottom = old.Bottom;
        var west = handle is AnnotationHandle.West or AnnotationHandle.NorthWest or AnnotationHandle.SouthWest;
        var east = handle is AnnotationHandle.East or AnnotationHandle.NorthEast or AnnotationHandle.SouthEast;
        var north = handle is AnnotationHandle.North or AnnotationHandle.NorthWest or AnnotationHandle.NorthEast;
        var south = handle is AnnotationHandle.South or AnnotationHandle.SouthWest or AnnotationHandle.SouthEast;
        if (!(west || east || north || south)) return original;

        if (west) left = p.X;
        if (east) right = p.X;
        if (north) top = p.Y;
        if (south) bottom = p.Y;

        if (fromCenter)
        {
            if (west) right = center.X * 2 - left;
            if (east) left = center.X * 2 - right;
            if (north) bottom = center.Y * 2 - top;
            if (south) top = center.Y * 2 - bottom;
        }

        // Text and step markers keep their proportions: their content defines the shape.
        keepAspect |= original is TextAnnotation or StepAnnotation;
        if (keepAspect && old.Width > 0 && old.Height > 0)
        {
            var ratio = old.Width / old.Height;
            var width = Math.Abs(right - left);
            var height = Math.Abs(bottom - top);
            var horizontalOnly = (west || east) && !(north || south);
            var verticalOnly = (north || south) && !(west || east);
            if (horizontalOnly || (!verticalOnly && width / ratio >= height)) height = width / ratio;
            else width = height * ratio;

            if (horizontalOnly)
            {
                top = center.Y - height / 2;
                bottom = center.Y + height / 2;
            }
            else if (verticalOnly)
            {
                left = center.X - width / 2;
                right = center.X + width / 2;
            }
            else if (fromCenter)
            {
                left = center.X - width / 2;
                right = center.X + width / 2;
                top = center.Y - height / 2;
                bottom = center.Y + height / 2;
            }
            else
            {
                // Grow from the fixed corner towards the side the pointer is on.
                var fixedX = west ? old.Right : old.X;
                var fixedY = north ? old.Bottom : old.Y;
                left = fixedX;
                right = fixedX + (p.X < fixedX ? -width : width);
                top = fixedY;
                bottom = fixedY + (p.Y < fixedY ? -height : height);
            }
        }

        var local = RectD.FromPoints(new PointD(left, top), new PointD(right, bottom));
        local = local with { Width = Math.Max(1, local.Width), Height = Math.Max(1, local.Height) };

        // The box was edited in the annotation's own, unrotated space. Rotation happens around the centre of
        // the box, so the new centre has to be carried back for the fixed side to stay put on screen.
        var newCenter = original.Rotation == 0 ? local.Center : local.Center.RotateAround(center, original.Rotation);
        return original.WithBounds(RectD.FromCenter(newCenter, local.Width, local.Height));
    }

    /// <summary>Returns the annotation turned so that its rotation handle points at <paramref name="pointer"/>.</summary>
    public static Annotation Rotate(Annotation original, PointD pointer, bool snap)
    {
        if (!original.SupportsRotation) return original;
        var c = original.Bounds.Center;
        var degrees = Math.Atan2(pointer.Y - c.Y, pointer.X - c.X) * 180 / Math.PI + 90;
        if (snap) degrees = Math.Round(degrees / RotationSnap) * RotationSnap;
        degrees %= 360;
        if (degrees > 180) degrees -= 360;
        if (degrees <= -180) degrees += 360;
        return original with { Rotation = degrees };
    }
}

/// <summary>The annotations the user has selected, in selection order.</summary>
public sealed class AnnotationSelectionService(AnnotationCollection annotations)
{
    private readonly HashSet<Guid> _ids = [];

    public event Action? Changed;

    public int Count => _ids.Count;
    public bool IsEmpty => _ids.Count == 0;
    public IReadOnlySet<Guid> Ids => _ids;

    public bool Contains(Guid id) => _ids.Contains(id);

    /// <summary>The selected annotations in drawing order, bottom to top.</summary>
    public List<Annotation> Items()
    {
        var result = new List<Annotation>(_ids.Count);
        if (_ids.Count == 0) return result;
        foreach (var annotation in annotations.Snapshot())
            if (_ids.Contains(annotation.Id)) result.Add(annotation);
        return result;
    }

    /// <summary>The selected annotation when exactly one is selected.</summary>
    public Annotation? Single => _ids.Count == 1 ? annotations.Find(_ids.First()) : null;

    public void Select(Guid id)
    {
        if (_ids.Count == 1 && _ids.Contains(id)) return;
        _ids.Clear();
        _ids.Add(id);
        Changed?.Invoke();
    }

    /// <summary>Shift+Click: adds the annotation to the selection, or removes it when it is already selected.</summary>
    public void Toggle(Guid id)
    {
        if (!_ids.Remove(id)) _ids.Add(id);
        Changed?.Invoke();
    }

    public void SelectMany(IEnumerable<Guid> ids, bool additive = false)
    {
        if (!additive) _ids.Clear();
        _ids.UnionWith(ids);
        Changed?.Invoke();
    }

    public void SelectAll() => SelectMany(annotations.Select(a => a.Id));

    public bool Clear()
    {
        if (_ids.Count == 0) return false;
        _ids.Clear();
        Changed?.Invoke();
        return true;
    }

    /// <summary>Drops ids of annotations that no longer exist, for example after an undo.</summary>
    public void Prune()
    {
        if (_ids.Count > 0 && _ids.RemoveWhere(id => annotations.IndexOf(id) < 0) > 0) Changed?.Invoke();
    }
}

public readonly record struct ToolbarLayout(double ToolbarX, double ToolbarY, double PanelX, double PanelY, bool Outside);

/// <summary>Decides where the floating editing toolbar and its properties panel go.</summary>
public static class ToolbarPlacement
{
    /// <summary>
    /// Places the properties panel and, below it, the toolbar as one stack. The stack goes under the capture
    /// region, right aligned with it; above the region when there is no room underneath; and inside the
    /// region's bottom edge when neither side has room. All values are surface units of one overlay window.
    /// </summary>
    /// <param name="panelHeight">0 when the properties panel is hidden.</param>
    public static ToolbarLayout Compute(
        RectD selection, double toolbarWidth, double toolbarHeight, double panelWidth, double panelHeight,
        double surfaceWidth, double surfaceHeight, double gap = 8, double margin = 8)
    {
        var stackHeight = toolbarHeight + (panelHeight > 0 ? panelHeight + gap : 0);
        var below = selection.Bottom + gap;
        var above = selection.Y - gap - stackHeight;

        double top;
        var outside = true;
        if (below + stackHeight + margin <= surfaceHeight) top = below;
        else if (above >= margin) top = above;
        else
        {
            top = Math.Min(selection.Bottom, surfaceHeight) - gap - stackHeight;
            outside = false;
        }

        top = Math.Clamp(top, margin, Math.Max(margin, surfaceHeight - stackHeight - margin));
        var toolbarY = top + (panelHeight > 0 ? panelHeight + gap : 0);
        return new ToolbarLayout(Align(toolbarWidth), toolbarY, Align(panelWidth), top, outside);

        double Align(double width) => Math.Clamp(selection.Right - width, margin, Math.Max(margin, surfaceWidth - width - margin));
    }

    /// <summary>A fixed toolbar at the top or bottom centre of the surface.</summary>
    public static ToolbarLayout ComputeDocked(
        bool top, double toolbarWidth, double toolbarHeight, double panelWidth, double panelHeight,
        double surfaceWidth, double surfaceHeight, double gap = 8, double margin = 28)
    {
        var toolbarX = Math.Max(0, (surfaceWidth - toolbarWidth) / 2);
        var panelX = Math.Max(0, (surfaceWidth - panelWidth) / 2);
        return top
            ? new ToolbarLayout(toolbarX, margin, panelX, margin + toolbarHeight + gap, true)
            : new ToolbarLayout(toolbarX, surfaceHeight - margin - toolbarHeight, panelX, surfaceHeight - margin - toolbarHeight - gap - panelHeight, true);
    }
}
