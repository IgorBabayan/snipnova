namespace Snipnova.Core.Geometry;

/// <summary>
/// Pure coordinate transformations between the three spaces involved in a capture session:
/// virtual-desktop pixels (monitor layout reported by the OS), frame pixels (the captured bitmap)
/// and overlay-surface units (device independent units of one overlay window).
/// </summary>
public static class CoordinateMapper
{
    public static ScreenRect VirtualBounds(IEnumerable<ScreenRect> monitors)
    {
        var result = ScreenRect.Empty;
        foreach (var m in monitors) result = result.Union(m);
        return result;
    }

    /// <summary>
    /// Maps a rectangle in virtual-desktop coordinates into frame pixels. The frame normally has the same size
    /// as the virtual desktop; when it does not (for example a portal screenshot of a scaled Wayland output)
    /// the rectangle is scaled proportionally.
    /// </summary>
    public static ScreenRect VirtualToFrame(ScreenRect rect, ScreenRect virtualBounds, int frameWidth, int frameHeight)
    {
        if (virtualBounds.IsEmpty) return ScreenRect.Empty;
        if (virtualBounds.Width == frameWidth && virtualBounds.Height == frameHeight)
            return rect.Offset(-virtualBounds.X, -virtualBounds.Y);

        var sx = (double)frameWidth / virtualBounds.Width;
        var sy = (double)frameHeight / virtualBounds.Height;
        var left = (int)Math.Round((rect.X - virtualBounds.X) * sx);
        var top = (int)Math.Round((rect.Y - virtualBounds.Y) * sy);
        var right = (int)Math.Round((rect.Right - virtualBounds.X) * sx);
        var bottom = (int)Math.Round((rect.Bottom - virtualBounds.Y) * sy);
        return ScreenRect.FromEdges(left, top, right, bottom);
    }

    /// <summary>Maps a point on an overlay surface to a frame pixel inside <paramref name="monitorFrameRect"/>.</summary>
    public static ScreenPoint SurfaceToFrame(double x, double y, double surfaceWidth, double surfaceHeight, ScreenRect monitorFrameRect)
    {
        if (surfaceWidth <= 0 || surfaceHeight <= 0) return new ScreenPoint(monitorFrameRect.X, monitorFrameRect.Y);
        var fx = monitorFrameRect.X + (int)Math.Floor(x * monitorFrameRect.Width / surfaceWidth);
        var fy = monitorFrameRect.Y + (int)Math.Floor(y * monitorFrameRect.Height / surfaceHeight);
        return new ScreenPoint(fx, fy);
    }

    /// <summary>Maps a frame rectangle to overlay-surface units. The result may lie partly or fully outside the surface.</summary>
    public static (double X, double Y, double Width, double Height) FrameToSurface(
        ScreenRect rect, double surfaceWidth, double surfaceHeight, ScreenRect monitorFrameRect)
    {
        if (monitorFrameRect.IsEmpty) return default;
        var sx = surfaceWidth / monitorFrameRect.Width;
        var sy = surfaceHeight / monitorFrameRect.Height;
        return ((rect.X - monitorFrameRect.X) * sx, (rect.Y - monitorFrameRect.Y) * sy, rect.Width * sx, rect.Height * sy);
    }
}

public static class DpiMath
{
    public const double DefaultDpi = 96.0;

    public static double ScaleFromDpi(double dpi) => dpi <= 0 ? 1.0 : dpi / DefaultDpi;
    public static int ToPhysical(double logical, double scale) => (int)Math.Round(logical * scale, MidpointRounding.AwayFromZero);
    public static double ToLogical(int physical, double scale) => scale <= 0 ? physical : physical / scale;
}
