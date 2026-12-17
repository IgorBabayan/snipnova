using System.Runtime.InteropServices;
using Snipnova.Core.Geometry;

namespace Snipnova.Core.Imaging;

/// <summary>
/// A 32-bit BGRA image stored in unmanaged memory so that large screenshots never land on the
/// large object heap and can be released deterministically.
/// </summary>
public sealed unsafe class PixelBuffer : IDisposable
{
    private nint _pointer;

    private PixelBuffer(int width, int height, bool isOpaque)
    {
        Width = width;
        Height = height;
        IsOpaque = isOpaque;
        _pointer = (nint)NativeMemory.Alloc((nuint)((long)width * height * 4));
    }

    ~PixelBuffer() => Release();

    public int Width { get; }
    public int Height { get; }
    public int Stride => Width * 4;
    public long ByteLength => (long)Stride * Height;

    /// <summary>When true the alpha channel carries no information and must be ignored (treated as 255).</summary>
    public bool IsOpaque { get; }

    public bool IsDisposed => _pointer == 0;

    public nint Pointer
    {
        get
        {
            ObjectDisposedException.ThrowIf(_pointer == 0, this);
            return _pointer;
        }
    }

    public static PixelBuffer Allocate(int width, int height, bool isOpaque)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(width);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(height);
        return new PixelBuffer(width, height, isOpaque);
    }

    public Span<byte> Row(int y)
    {
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual((uint)y, (uint)Height);
        return new Span<byte>((byte*)Pointer + (long)y * Stride, Stride);
    }

    /// <summary>The colour of one pixel as (red, green, blue). Coordinates outside the image are clamped to its edge.</summary>
    public (byte R, byte G, byte B) GetPixel(int x, int y)
    {
        x = Math.Clamp(x, 0, Width - 1);
        y = Math.Clamp(y, 0, Height - 1);
        var p = (byte*)Pointer + (long)y * Stride + (long)x * 4;
        return (p[2], p[1], p[0]);
    }

    /// <summary>Copies rows from a foreign bitmap with an arbitrary stride.</summary>
    public void CopyFrom(nint source, int sourceStride)
    {
        var dst = (byte*)Pointer;
        var src = (byte*)source;
        if (sourceStride == Stride)
        {
            Buffer.MemoryCopy(src, dst, ByteLength, ByteLength);
            return;
        }

        for (var y = 0; y < Height; y++)
            Buffer.MemoryCopy(src + (long)y * sourceStride, dst + (long)y * Stride, Stride, Stride);
    }

    /// <summary>Returns a copy of the given region. The region is clipped to the image.</summary>
    public PixelBuffer Crop(ScreenRect region)
    {
        var r = region.Intersect(new ScreenRect(0, 0, Width, Height));
        if (r.IsEmpty) throw new ArgumentException("The crop region does not intersect the image.", nameof(region));

        var result = new PixelBuffer(r.Width, r.Height, IsOpaque);
        var src = (byte*)Pointer + (long)r.Y * Stride + (long)r.X * 4;
        var dst = (byte*)result._pointer;
        long rowBytes = result.Stride;
        for (var y = 0; y < r.Height; y++)
            Buffer.MemoryCopy(src + (long)y * Stride, dst + y * rowBytes, rowBytes, rowBytes);
        return result;
    }

    public void Dispose()
    {
        Release();
        GC.SuppressFinalize(this);
    }

    private void Release()
    {
        var p = Interlocked.Exchange(ref _pointer, 0);
        if (p != 0) NativeMemory.Free((void*)p);
    }
}
