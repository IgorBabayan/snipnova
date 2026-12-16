using Snipnova.Application.Abstractions;
using Snipnova.Core.Capture;
using Snipnova.Core.Geometry;
using Snipnova.Core.Imaging;
using static Snipnova.Platform.Linux.X11.Xlib;

namespace Snipnova.Platform.Linux.X11;

/// <summary>Captures the root window with XGetImage. The connection is opened once and reused for every capture.</summary>
public sealed unsafe class X11ScreenCaptureService : IScreenCaptureService, IDisposable
{
    private readonly Lock _gate = new();
    private nint _display;

    public Task<CapturedFrame> CaptureDesktopAsync(ScreenRect virtualBounds, bool includeCursor, CancellationToken cancellationToken) =>
        Task.Run(() => new CapturedFrame(Capture(virtualBounds, includeCursor), virtualBounds), cancellationToken);

    public void Dispose()
    {
        lock (_gate)
        {
            if (_display != 0) CloseOwnedDisplay(_display);
            _display = 0;
        }
    }

    private PixelBuffer Capture(ScreenRect bounds, bool includeCursor)
    {
        lock (_gate)
        {
            if (_display == 0) _display = OpenOwnedDisplay();
            var root = XDefaultRootWindow(_display);
            var buffer = GetImage(_display, root, bounds.X, bounds.Y, bounds.Width, bounds.Height)
                ?? throw new InvalidOperationException("The X server refused to return the screen contents.");
            if (includeCursor) DrawCursor(_display, buffer, bounds);
            return buffer;
        }
    }

    internal static PixelBuffer? GetImage(nint display, nuint drawable, int x, int y, int width, int height)
    {
        ResetError();
        var image = XGetImage(display, drawable, x, y, (uint)width, (uint)height, nuint.MaxValue, ZPixmap);
        if (image == null || TakeError() != 0)
        {
            if (image != null) XDestroyImage(image);
            return null;
        }

        try
        {
            if (image->bits_per_pixel != 32) return null;
            var buffer = PixelBuffer.Allocate(image->width, image->height, isOpaque: true);
            buffer.CopyFrom((nint)image->data, image->bytes_per_line);
            // TrueColor visuals on little-endian machines are already BGRX. Anything else is swapped once.
            if (image->red_mask == 0xFF && image->blue_mask == 0xFF0000) SwapRedBlue(buffer);
            return buffer;
        }
        finally
        {
            XDestroyImage(image);
        }
    }

    private static void SwapRedBlue(PixelBuffer buffer)
    {
        var p = (byte*)buffer.Pointer;
        var end = p + buffer.ByteLength;
        for (; p < end; p += 4) (p[0], p[2]) = (p[2], p[0]);
    }

    private static void DrawCursor(nint display, PixelBuffer target, ScreenRect bounds)
    {
        if (XFixesQueryExtension(display, out _, out _) == 0) return;
        var cursor = XFixesGetCursorImage(display);
        if (cursor == null) return;
        try
        {
            var originX = cursor->x - cursor->xhot - bounds.X;
            var originY = cursor->y - cursor->yhot - bounds.Y;
            for (var cy = 0; cy < cursor->height; cy++)
            {
                var ty = originY + cy;
                if ((uint)ty >= (uint)target.Height) continue;
                var row = target.Row(ty);
                for (var cx = 0; cx < cursor->width; cx++)
                {
                    var tx = originX + cx;
                    if ((uint)tx >= (uint)target.Width) continue;
                    // Each pixel is a premultiplied ARGB value stored in an unsigned long.
                    var argb = (uint)cursor->pixels[cy * cursor->width + cx];
                    var a = argb >> 24;
                    if (a == 0) continue;
                    var inv = 255 - a;
                    var o = tx * 4;
                    row[o] = (byte)((argb & 0xFF) + row[o] * inv / 255);
                    row[o + 1] = (byte)(((argb >> 8) & 0xFF) + row[o + 1] * inv / 255);
                    row[o + 2] = (byte)(((argb >> 16) & 0xFF) + row[o + 2] * inv / 255);
                }
            }
        }
        finally
        {
            XFree(cursor);
        }
    }
}
