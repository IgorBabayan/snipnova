using System.Buffers.Binary;
using SkiaSharp;
using Snipnova.Application.Abstractions;
using Snipnova.Core.Imaging;

namespace Snipnova.Infrastructure.Imaging;

/// <summary>Encodes directly from the unmanaged pixel buffer; no intermediate bitmap copies are made.</summary>
public sealed class SkiaImageEncoderService : IImageEncoderService
{
    public void Encode(PixelBuffer image, ImageFormat format, int quality, Stream destination)
    {
        if (format == ImageFormat.Bmp)
        {
            WriteBmp(image, destination);
            return;
        }

        quality = Math.Clamp(quality, 1, 100);
        var info = new SKImageInfo(image.Width, image.Height, SKColorType.Bgra8888, image.IsOpaque ? SKAlphaType.Opaque : SKAlphaType.Premul);
        using var pixmap = new SKPixmap(info, image.Pointer, image.Stride);
        using var stream = new SKManagedWStream(destination);
        var ok = format switch
        {
            // Sub/Up filtering with the default zlib level is close to the smallest output at a fraction of the cost of trying every filter.
            ImageFormat.Png => pixmap.Encode(stream, new SKPngEncoderOptions(SKPngEncoderFilterFlags.Sub | SKPngEncoderFilterFlags.Up, 6)),
            ImageFormat.Jpeg => pixmap.Encode(stream, new SKJpegEncoderOptions(quality, SKJpegEncoderDownsample.Downsample420, SKJpegEncoderAlphaOption.Ignore)),
            ImageFormat.WebP => pixmap.Encode(stream, new SKWebpEncoderOptions(SKWebpEncoderCompression.Lossy, quality)),
            _ => throw new ArgumentOutOfRangeException(nameof(format)),
        };

        if (!ok) throw new InvalidOperationException($"Encoding the screenshot as {format} failed.");
        stream.Flush();
    }

    /// <summary>Writes an uncompressed 24-bit bottom-up BMP, the variant every viewer understands.</summary>
    private static void WriteBmp(PixelBuffer image, Stream destination)
    {
        var rowSize = (image.Width * 3 + 3) & ~3;
        var dataSize = rowSize * image.Height;
        Span<byte> header = stackalloc byte[54];
        header.Clear();
        header[0] = (byte)'B';
        header[1] = (byte)'M';
        BinaryPrimitives.WriteInt32LittleEndian(header[2..], 54 + dataSize);
        BinaryPrimitives.WriteInt32LittleEndian(header[10..], 54);
        BinaryPrimitives.WriteInt32LittleEndian(header[14..], 40);
        BinaryPrimitives.WriteInt32LittleEndian(header[18..], image.Width);
        BinaryPrimitives.WriteInt32LittleEndian(header[22..], image.Height);
        BinaryPrimitives.WriteInt16LittleEndian(header[26..], 1);
        BinaryPrimitives.WriteInt16LittleEndian(header[28..], 24);
        BinaryPrimitives.WriteInt32LittleEndian(header[34..], dataSize);
        BinaryPrimitives.WriteInt32LittleEndian(header[38..], 3780);
        BinaryPrimitives.WriteInt32LittleEndian(header[42..], 3780);
        destination.Write(header);

        var row = new byte[rowSize];
        for (var y = image.Height - 1; y >= 0; y--)
        {
            var src = image.Row(y);
            for (int x = 0, s = 0, d = 0; x < image.Width; x++, s += 4, d += 3)
            {
                row[d] = src[s];
                row[d + 1] = src[s + 1];
                row[d + 2] = src[s + 2];
            }

            destination.Write(row);
        }
    }
}
