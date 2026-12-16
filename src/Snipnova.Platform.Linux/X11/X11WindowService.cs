using System.Text;
using Snipnova.Application.Abstractions;
using Snipnova.Core.Capture;
using Snipnova.Core.Geometry;
using Snipnova.Core.Imaging;
using static Snipnova.Platform.Linux.X11.Xlib;

namespace Snipnova.Platform.Linux.X11;

/// <summary>Window discovery through EWMH properties that every mainstream X11 window manager maintains.</summary>
public sealed unsafe class X11WindowService : IWindowEnumerationService, IWindowCaptureService, IDisposable
{
    private static readonly int OwnProcessId = Environment.ProcessId;
    private readonly Lock _gate = new();
    private readonly Dictionary<string, nuint> _atoms = [];
    private nint _display;
    private nuint _root;

    public IReadOnlyList<WindowInfo> GetVisibleWindows()
    {
        lock (_gate)
        {
            Connect();
            var stacking = GetLongs(_root, "_NET_CLIENT_LIST_STACKING", XA_WINDOW);
            var currentDesktop = GetLongs(_root, "_NET_CURRENT_DESKTOP", XA_CARDINAL) is [var d, ..] ? d : nuint.MaxValue;
            var list = new List<WindowInfo>(stacking.Length);
            // The property lists windows bottom to top; callers expect top to bottom.
            for (var i = stacking.Length - 1; i >= 0; i--)
                if (Describe(stacking[i], currentDesktop, strict: true) is { } info)
                    list.Add(info);
            return list;
        }
    }

    public WindowInfo? GetForegroundWindow()
    {
        lock (_gate)
        {
            Connect();
            return GetLongs(_root, "_NET_ACTIVE_WINDOW", XA_WINDOW) is [var w, ..] && w != 0 ? Describe(w, nuint.MaxValue, strict: false) : null;
        }
    }

    public void Activate(nint handle)
    {
        if (handle == 0) return;
        lock (_gate)
        {
            Connect();
            var e = new XEvent { type = ClientMessage, send_event = 1, display = _display, window = (nuint)handle, message_type = Atom("_NET_ACTIVE_WINDOW"), format = 32 };
            e.data[0] = 2; // source indication: pager / direct user action
            ResetError();
            XSendEvent(_display, _root, 0, SubstructureNotifyMask | SubstructureRedirectMask, &e);
            XSync(_display, 0);
            TakeError();
        }
    }

    public ScreenPoint? GetCursorPosition()
    {
        lock (_gate)
        {
            Connect();
            return XQueryPointer(_display, _root, out _, out _, out var x, out var y, out _, out _, out _) != 0 ? new ScreenPoint(x, y) : null;
        }
    }

    public PixelBuffer? GetWindowIcon(nint handle)
    {
        lock (_gate)
        {
            Connect();
            // _NET_WM_ICON is a sequence of [width, height, ARGB pixels...] blocks.
            var data = GetLongs((nuint)handle, "_NET_WM_ICON", XA_CARDINAL, maxItems: 1 << 20);
            int best = -1, bestSize = 0;
            for (var i = 0; i + 2 <= data.Length;)
            {
                int w = (int)data[i], h = (int)data[i + 1];
                if (w <= 0 || h <= 0 || (long)i + 2 + (long)w * h > data.Length) break;
                // Prefer the smallest icon that is at least 32 px, otherwise the largest available.
                if (best < 0 || (bestSize < 32 && w > bestSize) || (w >= 32 && w < bestSize))
                {
                    best = i;
                    bestSize = w;
                }

                i += 2 + w * h;
            }

            if (best < 0) return null;
            int width = (int)data[best], height = (int)data[best + 1];
            var buffer = PixelBuffer.Allocate(width, height, isOpaque: false);
            var dst = (uint*)buffer.Pointer;
            for (var p = 0; p < width * height; p++)
            {
                var argb = (uint)data[best + 2 + p];
                var a = argb >> 24;
                // Premultiply for the renderer.
                var r = ((argb >> 16) & 0xFF) * a / 255;
                var g = ((argb >> 8) & 0xFF) * a / 255;
                var b = (argb & 0xFF) * a / 255;
                dst[p] = a << 24 | r << 16 | g << 8 | b;
            }

            return buffer;
        }
    }

    /// <summary>True when a compositing manager keeps off-screen copies of windows, which makes covered windows capturable.</summary>
    public bool HasCompositingManager()
    {
        lock (_gate)
        {
            Connect();
            return XGetSelectionOwner(_display, Atom("_NET_WM_CM_S0")) != 0;
        }
    }

    public Task<PixelBuffer?> CaptureWindowAsync(WindowInfo window, CancellationToken cancellationToken) => Task.Run(() =>
    {
        lock (_gate)
        {
            Connect();
            if (XGetSelectionOwner(_display, Atom("_NET_WM_CM_S0")) == 0) return null;

            // Capture the outermost (frame) window so that server-side decorations are included.
            var frame = (nuint)window.Handle;
            ResetError();
            while (XQueryTree(_display, frame, out _, out var parent, out var children, out _) != 0)
            {
                if (children != null) XFree(children);
                if (parent == 0 || parent == _root) break;
                frame = parent;
            }

            if (TakeError() != 0 || XGetWindowAttributes(_display, frame, out var attributes) == 0) return null;
            XTranslateCoordinates(_display, frame, _root, 0, 0, out var originX, out var originY, out _);
            using var full = X11ScreenCaptureService.GetImage(_display, frame, 0, 0, attributes.width, attributes.height);
            if (full is null) return null;
            var visible = window.Bounds.Offset(-originX, -originY).Intersect(new ScreenRect(0, 0, full.Width, full.Height));
            return visible.IsEmpty ? null : full.Crop(visible);
        }
    }, cancellationToken);

    public void Dispose()
    {
        lock (_gate)
        {
            if (_display != 0) CloseOwnedDisplay(_display);
            _display = 0;
        }
    }

    private void Connect()
    {
        if (_display != 0) return;
        _display = OpenOwnedDisplay();
        _root = XDefaultRootWindow(_display);
    }

    private nuint Atom(string name)
    {
        if (!_atoms.TryGetValue(name, out var atom)) _atoms[name] = atom = XInternAtom(_display, name, 0);
        return atom;
    }

    private WindowInfo? Describe(nuint window, nuint currentDesktop, bool strict)
    {
        ResetError();
        if (XGetWindowAttributes(_display, window, out var attributes) == 0 || TakeError() != 0) return null;
        if (attributes.map_state != IsViewable) return null;

        var pid = GetLongs(window, "_NET_WM_PID", XA_CARDINAL) is [var p, ..] ? (int)p : 0;
        if (pid == OwnProcessId) return null;

        if (strict)
        {
            if (currentDesktop != nuint.MaxValue && GetLongs(window, "_NET_WM_DESKTOP", XA_CARDINAL) is [var desktop, ..] &&
                desktop != currentDesktop && (uint)desktop != uint.MaxValue)
                return null;

            foreach (var type in GetLongs(window, "_NET_WM_WINDOW_TYPE", XA_ATOM))
                if (type == Atom("_NET_WM_WINDOW_TYPE_DESKTOP") || type == Atom("_NET_WM_WINDOW_TYPE_DOCK"))
                    return null;

            foreach (var state in GetLongs(window, "_NET_WM_STATE", XA_ATOM))
                if (state == Atom("_NET_WM_STATE_HIDDEN"))
                    return null;
        }

        XTranslateCoordinates(_display, window, _root, 0, 0, out var x, out var y, out _);
        int left = x, top = y, right = x + attributes.width, bottom = y + attributes.height;

        // Client-side decorated windows include an invisible shadow margin; server-side decorations add a frame.
        if (GetLongs(window, "_GTK_FRAME_EXTENTS", XA_CARDINAL) is [var gl, var gr, var gt, var gb, ..])
        {
            left += (int)gl; right -= (int)gr; top += (int)gt; bottom -= (int)gb;
        }
        else if (GetLongs(window, "_NET_FRAME_EXTENTS", XA_CARDINAL) is [var fl, var fr, var ft, var fb, ..])
        {
            left -= (int)fl; right += (int)fr; top -= (int)ft; bottom += (int)fb;
        }

        var bounds = ScreenRect.FromEdges(left, top, right, bottom);
        if (bounds.IsEmpty) return null;

        var title = GetString(window, "_NET_WM_NAME", Atom("UTF8_STRING")) ?? GetString(window, "WM_NAME", AnyPropertyType) ?? "";
        // WM_CLASS holds "instance\0class\0"; the class is the human friendly application name.
        var wmClass = GetString(window, "WM_CLASS", XA_STRING, keepNulls: true);
        var appName = wmClass?.Split('\0', StringSplitOptions.RemoveEmptyEntries) is { Length: > 0 } parts ? parts[^1] : "";
        return new WindowInfo((nint)window, title, appName, bounds, pid);
    }

    private nuint[] GetLongs(nuint window, string property, nuint type, int maxItems = 1024)
    {
        ResetError();
        var status = XGetWindowProperty(_display, window, Atom(property), 0, maxItems, 0, type, out _, out var format, out var count, out _, out var data);
        var failed = TakeError() != 0 || status != 0;
        if (data == null) return [];
        try
        {
            if (failed || format != 32 || count == 0) return [];
            // Format 32 items are delivered as C longs, which are 64 bits wide here.
            return new ReadOnlySpan<nuint>(data, (int)count).ToArray();
        }
        finally
        {
            XFree(data);
        }
    }

    private string? GetString(nuint window, string property, nuint type, bool keepNulls = false)
    {
        ResetError();
        var status = XGetWindowProperty(_display, window, Atom(property), 0, 1024, 0, type, out _, out var format, out var count, out _, out var data);
        var failed = TakeError() != 0 || status != 0;
        if (data == null) return null;
        try
        {
            if (failed || format != 8 || count == 0) return null;
            var text = Encoding.UTF8.GetString(data, (int)count);
            return keepNulls ? text : text.TrimEnd('\0');
        }
        finally
        {
            XFree(data);
        }
    }
}
