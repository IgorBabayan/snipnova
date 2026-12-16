using System.Runtime.InteropServices;
using System.Runtime.Versioning;

[assembly: SupportedOSPlatform("linux")]

namespace Snipnova.Platform.Linux.X11;

[StructLayout(LayoutKind.Sequential)]
internal unsafe struct XImage
{
    public int width, height;
    public int xoffset;
    public int format;
    public byte* data;
    public int byte_order;
    public int bitmap_unit;
    public int bitmap_bit_order;
    public int bitmap_pad;
    public int depth;
    public int bytes_per_line;
    public int bits_per_pixel;
    public nuint red_mask, green_mask, blue_mask;
}

[StructLayout(LayoutKind.Sequential)]
internal struct XWindowAttributes
{
    public int x, y, width, height, border_width, depth;
    public nint visual;
    public nuint root;
    public int @class, bit_gravity, win_gravity, backing_store;
    public nuint backing_planes, backing_pixel;
    public int save_under;
    public nuint colormap;
    public int map_installed, map_state;
    public nint all_event_masks, your_event_mask, do_not_propagate_mask;
    public int override_redirect;
    public nint screen;
}

[StructLayout(LayoutKind.Sequential)]
internal unsafe struct XFixesCursorImage
{
    public short x, y;
    public ushort width, height;
    public ushort xhot, yhot;
    public nuint cursor_serial;
    public nuint* pixels;
}

/// <summary>XEvent is a union padded to 24 longs; only the members that are read are mapped.</summary>
[StructLayout(LayoutKind.Explicit, Size = 192)]
internal unsafe struct XEvent
{
    [FieldOffset(0)] public int type;

    // XKeyEvent
    [FieldOffset(80)] public uint key_state;
    [FieldOffset(84)] public uint key_keycode;

    // XClientMessageEvent
    [FieldOffset(16)] public int send_event;
    [FieldOffset(24)] public nint display;
    [FieldOffset(32)] public nuint window;
    [FieldOffset(40)] public nuint message_type;
    [FieldOffset(48)] public int format;
    [FieldOffset(56)] public fixed long data[5];
}

[StructLayout(LayoutKind.Sequential)]
internal struct XErrorEvent
{
    public int type;
    public nint display;
    public nuint resourceid;
    public nuint serial;
    public byte error_code;
    public byte request_code;
    public byte minor_code;
}

internal static unsafe partial class Xlib
{
    private const string X11 = "libX11.so.6";
    private const string XFixes = "libXfixes.so.3";

    public const int ZPixmap = 2;
    public const int IsViewable = 2;
    public const int KeyPress = 2;
    public const int ClientMessage = 33;
    public const int GrabModeAsync = 1;
    public const uint ShiftMask = 1, LockMask = 2, ControlMask = 4, Mod1Mask = 8, Mod2Mask = 16, Mod4Mask = 64;
    public const nint SubstructureNotifyMask = 1 << 19, SubstructureRedirectMask = 1 << 20;
    public const byte BadAccess = 10;
    public const nuint AnyPropertyType = 0;
    public const nuint XA_ATOM = 4, XA_CARDINAL = 6, XA_STRING = 31, XA_WINDOW = 33;

    [LibraryImport(X11, StringMarshalling = StringMarshalling.Utf8)] public static partial nint XOpenDisplay(string? name);
    [LibraryImport(X11)] public static partial int XCloseDisplay(nint display);
    [LibraryImport(X11)] public static partial nuint XDefaultRootWindow(nint display);
    [LibraryImport(X11)] public static partial int XConnectionNumber(nint display);
    [LibraryImport(X11)] public static partial int XFlush(nint display);
    [LibraryImport(X11)] public static partial int XSync(nint display, int discard);
    [LibraryImport(X11)] public static partial int XPending(nint display);
    [LibraryImport(X11)] public static partial int XNextEvent(nint display, XEvent* e);
    [LibraryImport(X11)] public static partial int XFree(void* data);
    [LibraryImport(X11, StringMarshalling = StringMarshalling.Utf8)] public static partial nuint XInternAtom(nint display, string name, int onlyIfExists);
    [LibraryImport(X11)] public static partial nuint XGetSelectionOwner(nint display, nuint selection);
    [LibraryImport(X11)] public static partial XImage* XGetImage(nint display, nuint drawable, int x, int y, uint width, uint height, nuint planeMask, int format);
    [LibraryImport(X11)] public static partial int XDestroyImage(XImage* image);
    [LibraryImport(X11)] public static partial int XGetWindowAttributes(nint display, nuint window, out XWindowAttributes attributes);
    [LibraryImport(X11)] public static partial int XTranslateCoordinates(nint display, nuint src, nuint dst, int x, int y, out int dx, out int dy, out nuint child);
    [LibraryImport(X11)] public static partial int XQueryPointer(nint display, nuint window, out nuint root, out nuint child, out int rootX, out int rootY, out int winX, out int winY, out uint mask);
    [LibraryImport(X11)] public static partial int XQueryTree(nint display, nuint window, out nuint root, out nuint parent, out nuint* children, out uint count);
    [LibraryImport(X11)] public static partial int XGetWindowProperty(nint display, nuint window, nuint property, nint offset, nint length, int delete,
        nuint reqType, out nuint actualType, out int actualFormat, out nuint itemCount, out nuint bytesAfter, out byte* data);
    [LibraryImport(X11)] public static partial int XSendEvent(nint display, nuint window, int propagate, nint eventMask, XEvent* e);
    [LibraryImport(X11, StringMarshalling = StringMarshalling.Utf8)] public static partial nuint XStringToKeysym(string name);
    [LibraryImport(X11)] public static partial byte XKeysymToKeycode(nint display, nuint keysym);
    [LibraryImport(X11)] public static partial int XGrabKey(nint display, int keycode, uint modifiers, nuint window, int ownerEvents, int pointerMode, int keyboardMode);
    [LibraryImport(X11)] public static partial int XUngrabKey(nint display, int keycode, uint modifiers, nuint window);
    [LibraryImport(X11)] public static partial nint XSetErrorHandler(delegate* unmanaged<nint, XErrorEvent*, int> handler);
    [LibraryImport(XFixes)] public static partial XFixesCursorImage* XFixesGetCursorImage(nint display);
    [LibraryImport(XFixes)] public static partial int XFixesQueryExtension(nint display, out int eventBase, out int errorBase);

    [StructLayout(LayoutKind.Sequential)]
    public struct PollFd
    {
        public int fd;
        public short events;
        public short revents;
    }

    [LibraryImport("libc", SetLastError = true)] public static partial int poll(PollFd* fds, nuint count, int timeout);
    [LibraryImport("libc", SetLastError = true)] public static partial int pipe(int* fds);
    [LibraryImport("libc", SetLastError = true)] public static partial nint read(int fd, void* buffer, nuint count);
    [LibraryImport("libc", SetLastError = true)] public static partial nint write(int fd, void* buffer, nuint count);
    [LibraryImport("libc")] public static partial int close(int fd);

    // The Xlib error handler is process wide and the default one terminates the process. Errors on our own
    // connections (a window that vanished mid-query, a key someone else grabbed) are recorded instead;
    // everything else is passed on to whoever installed a handler before us (Avalonia).
    private static readonly Lock HandlerLock = new();
    private static readonly HashSet<nint> OwnDisplays = [];
    private static delegate* unmanaged<nint, XErrorEvent*, int> _previousHandler;
    private static bool _handlerInstalled;
    // Xlib calls the handler on the thread that is reading the connection, i.e. the one inside XSync.
    [ThreadStatic] private static byte _lastError;

    public static nint OpenOwnedDisplay()
    {
        var display = XOpenDisplay(null);
        if (display == 0) throw new InvalidOperationException("Could not connect to the X server (is DISPLAY set?).");
        lock (HandlerLock)
        {
            OwnDisplays.Add(display);
            if (!_handlerInstalled)
            {
                _previousHandler = (delegate* unmanaged<nint, XErrorEvent*, int>)XSetErrorHandler(&OnError);
                _handlerInstalled = true;
            }
        }

        return display;
    }

    public static void CloseOwnedDisplay(nint display)
    {
        lock (HandlerLock) OwnDisplays.Remove(display);
        XCloseDisplay(display);
    }

    /// <summary>Clears the recorded error; call before a request whose failure must be detected.</summary>
    public static void ResetError() => _lastError = 0;

    /// <summary>Returns the error code recorded since <see cref="ResetError"/> (0 when none). Call after XSync.</summary>
    public static byte TakeError()
    {
        var error = _lastError;
        _lastError = 0;
        return error;
    }

    [UnmanagedCallersOnly]
    private static int OnError(nint display, XErrorEvent* e)
    {
        bool own;
        lock (HandlerLock) own = OwnDisplays.Contains(display);
        if (own)
        {
            _lastError = e->error_code;
            return 0;
        }

        return _previousHandler != null ? _previousHandler(display, e) : 0;
    }
}
