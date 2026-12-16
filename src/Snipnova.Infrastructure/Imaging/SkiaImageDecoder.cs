using SkiaSharp;
using Snipnova.Core.Imaging;

namespace Snipnova.Infrastructure.Imaging;

public static class SkiaImageDecoder
{
    /// <summary>Decodes an image file straight into a <see cref="PixelBuffer"/> without an intermediate bitmap.</summary>
    public static PixelBuffer DecodeFile(string path)
    {
        using var codec = SKCodec.Create(path) ?? throw new InvalidDataException($"'{path}' is not a readable image.");
        var info = new SKImageInfo(codec.Info.Width, codec.Info.Height, SKColorType.Bgra8888, SKAlphaType.Premul);
        var buffer = PixelBuffer.Allocate(info.Width, info.Height, isOpaque: codec.Info.AlphaType == SKAlphaType.Opaque);
        var result = codec.GetPixels(info, buffer.Pointer);
        if (result is SKCodecResult.Success or SKCodecResult.IncompleteInput) return buffer;
        buffer.Dispose();
        throw new InvalidDataException($"Decoding '{path}' failed: {result}.");
    }
}
