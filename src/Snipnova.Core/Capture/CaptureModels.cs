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

public static class MonitorLayout
{
    /// <summary>
    /// Turns what the system reported into the monitors a capture can use. A monitor without an area is dropped:
    /// that is what a display looks like when it was asked about in the middle of a mode change. When nothing
    /// usable is left, <paramref name="desktopBounds"/> stands in as one monitor, so the screen stays capturable.
    /// </summary>
    public static IReadOnlyList<MonitorInfo> Normalize(
        IReadOnlyList<MonitorInfo> reported, ScreenRect desktopBounds = default, double desktopScaling = 1)
    {
        var usable = 0;
        for (var i = 0; i < reported.Count; i++)
            if (!reported[i].Bounds.IsEmpty) usable++;

        // The usual case: everything is usable and already numbered, so nothing is allocated.
        if (usable == reported.Count && usable > 0) return reported;

        if (usable == 0)
        {
            return desktopBounds.IsEmpty
                ? []
                : [new MonitorInfo(0, "Display 1", desktopBounds, desktopScaling > 0 ? desktopScaling : 1, IsPrimary: true)];
        }

        var result = new MonitorInfo[usable];
        var next = 0;
        for (var i = 0; i < reported.Count; i++)
        {
            var monitor = reported[i];
            if (monitor.Bounds.IsEmpty) continue;
            result[next] = monitor.Index == next ? monitor : monitor with { Index = next };
            next++;
        }

        return result;
    }
}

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
