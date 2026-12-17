using Snipnova.Core.Editing;
using Snipnova.Core.Geometry;
using Snipnova.Core.Imaging;

namespace Snipnova.Core.Capture;

public enum CaptureMode
{
    Rectangle,
    ActiveWindow,
    Application,
    Fullscreen,
}

public sealed record MonitorInfo(int Index, string Name, ScreenRect Bounds, double Scaling, bool IsPrimary);

/// <summary>A top-level window. <see cref="Bounds"/> is the visible frame in virtual-desktop pixels, without drop shadow.</summary>
public sealed record WindowInfo(nint Handle, string Title, string AppName, ScreenRect Bounds, int ProcessId);

/// <summary>A snapshot of the whole desktop together with the virtual-desktop area it covers.</summary>
public sealed class CapturedFrame(PixelBuffer pixels, ScreenRect virtualBounds) : IDisposable
{
    public PixelBuffer Pixels { get; } = pixels;
    public ScreenRect VirtualBounds { get; } = virtualBounds;
    public ScreenRect FrameBounds => new(0, 0, Pixels.Width, Pixels.Height);

    public ScreenRect ToFrame(ScreenRect virtualRect) =>
        CoordinateMapper.VirtualToFrame(virtualRect, VirtualBounds, Pixels.Width, Pixels.Height);

    public void Dispose() => Pixels.Dispose();
}

/// <summary>
/// What the user picked in the capture overlay, in frame pixels. <paramref name="RememberOutput"/> is false for
/// a one-off choice (Ctrl+C, Ctrl+S, Ctrl+Shift+S), which must not replace the output targets the user has
/// configured. <paramref name="SaveAs"/> asks where to save this one screenshot, whatever the settings say.
/// <paramref name="Annotations"/> are drawn into the image, bottom to top; null when the screenshot was not
/// edited. <paramref name="Pin"/> keeps the result on screen in a floating window and
/// <paramref name="OpenExternal"/> hands it to the application the system uses for images.
/// </summary>
public sealed record CaptureSelection(
    CaptureMode Mode, ScreenRect FrameRect, WindowInfo? Window, bool CopyToClipboard, bool SaveToFile, bool RememberOutput = true,
    bool SaveAs = false, IReadOnlyList<Annotation>? Annotations = null, bool Pin = false, bool OpenExternal = false);

public static class WindowGeometry
{
    /// <summary>Returns the top-most window containing the point. <paramref name="windows"/> must be ordered top to bottom.</summary>
    public static WindowInfo? TopmostAt(IReadOnlyList<WindowInfo> windows, ScreenPoint point)
    {
        for (var i = 0; i < windows.Count; i++)
            if (windows[i].Bounds.Contains(point))
                return windows[i];
        return null;
    }

    /// <summary>True when any window above <paramref name="window"/> in the z-order covers part of it.</summary>
    public static bool IsOccluded(IReadOnlyList<WindowInfo> windows, WindowInfo window)
    {
        for (var i = 0; i < windows.Count; i++)
        {
            if (windows[i].Handle == window.Handle) return false;
            if (windows[i].Bounds.IntersectsWith(window.Bounds)) return true;
        }

        return false;
    }

    /// <summary>True when part of the window lies outside every monitor and therefore is missing from a desktop snapshot.</summary>
    public static bool IsPartlyOffscreen(WindowInfo window, IReadOnlyList<MonitorInfo> monitors)
    {
        long visible = 0;
        for (var i = 0; i < monitors.Count; i++) visible += window.Bounds.Intersect(monitors[i].Bounds).Area;
        return visible < window.Bounds.Area;
    }
}
