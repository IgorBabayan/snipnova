using Snipnova.Application.Abstractions;
using Snipnova.Core.Capture;
using Snipnova.Core.Geometry;
using Snipnova.Core.Imaging;
using Snipnova.Platform.Windows.Interop;
using static Snipnova.Platform.Windows.Interop.NativeMethods;

namespace Snipnova.Platform.Windows;

/// <summary>
/// Captures the virtual desktop with a single GDI BitBlt into a DIB section. For a one-shot still this is the
/// fastest path on Windows 11: it needs no capture session, no permission prompt and leaves no yellow border.
/// </summary>
public sealed unsafe class WindowsScreenCaptureService : IScreenCaptureService
{
    public Task<CapturedFrame> CaptureDesktopAsync(ScreenRect virtualBounds, bool includeCursor, CancellationToken cancellationToken) =>
        Task.Run(() => new CapturedFrame(Capture(virtualBounds, includeCursor), virtualBounds), cancellationToken);

    private static PixelBuffer Capture(ScreenRect bounds, bool includeCursor)
    {
        using var dib = new DibSection(bounds.Width, bounds.Height);
        var screen = GetDC(0);
        try
        {
            if (!BitBlt(dib.Dc, 0, 0, bounds.Width, bounds.Height, screen, bounds.X, bounds.Y, SRCCOPY | CAPTUREBLT))
                throw new InvalidOperationException($"The screen could not be captured (error {System.Runtime.InteropServices.Marshal.GetLastPInvokeError()}).");
        }
        finally
        {
            ReleaseDC(0, screen);
        }

        if (includeCursor) DrawCursor(dib.Dc, bounds);
        return dib.ToPixelBuffer(isOpaque: true);
    }

    private static void DrawCursor(nint dc, ScreenRect bounds)
    {
        var info = new CURSORINFO { cbSize = (uint)sizeof(CURSORINFO) };
        if (!GetCursorInfo(ref info) || (info.flags & CURSOR_SHOWING) == 0 || info.hCursor == 0) return;
        if (!GetIconInfo(info.hCursor, out var icon)) return;
        if (icon.hbmMask != 0) DeleteObject(icon.hbmMask);
        if (icon.hbmColor != 0) DeleteObject(icon.hbmColor);
        DrawIconEx(dc, info.ptScreenPos.X - (int)icon.xHotspot - bounds.X, info.ptScreenPos.Y - (int)icon.yHotspot - bounds.Y,
            info.hCursor, 0, 0, 0, 0, DI_NORMAL);
    }
}

/// <summary>A top-down 32-bit DIB section selected into its own memory DC.</summary>
internal sealed unsafe class DibSection : IDisposable
{
    private readonly nint _bitmap;
    private readonly nint _previous;

    public DibSection(int width, int height)
    {
        Width = width;
        Height = height;
        Dc = CreateCompatibleDC(0);
        var header = new BITMAPINFOHEADER
        {
            biSize = (uint)sizeof(BITMAPINFOHEADER),
            biWidth = width,
            biHeight = -height,
            biPlanes = 1,
            biBitCount = 32,
        };
        _bitmap = CreateDIBSection(Dc, &header, 0, out var bits, 0, 0);
        if (_bitmap == 0 || bits == 0)
        {
            DeleteDC(Dc);
            throw new OutOfMemoryException($"Could not allocate a {width}x{height} capture surface.");
        }

        Bits = bits;
        _previous = SelectObject(Dc, _bitmap);
    }

    public nint Dc { get; }
    public nint Bits { get; }
    public int Width { get; }
    public int Height { get; }

    public PixelBuffer ToPixelBuffer(bool isOpaque)
    {
        GdiFlush();
        var buffer = PixelBuffer.Allocate(Width, Height, isOpaque);
        buffer.CopyFrom(Bits, Width * 4);
        return buffer;
    }

    public void Dispose()
    {
        SelectObject(Dc, _previous);
        DeleteObject(_bitmap);
        DeleteDC(Dc);
    }
}
