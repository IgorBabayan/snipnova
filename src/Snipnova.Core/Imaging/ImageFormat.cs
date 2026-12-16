namespace Snipnova.Core.Imaging;

public enum ImageFormat
{
    Png,
    Jpeg,
    WebP,
    Bmp,
}

public static class ImageFormatExtensions
{
    public static string Extension(this ImageFormat format) => format switch
    {
        ImageFormat.Png => ".png",
        ImageFormat.Jpeg => ".jpg",
        ImageFormat.WebP => ".webp",
        ImageFormat.Bmp => ".bmp",
        _ => throw new ArgumentOutOfRangeException(nameof(format)),
    };

    public static bool IsLossy(this ImageFormat format) => format is ImageFormat.Jpeg or ImageFormat.WebP;

    public static bool TryFromExtension(string? extension, out ImageFormat format)
    {
        switch (extension?.TrimStart('.').ToLowerInvariant())
        {
            case "png": format = ImageFormat.Png; return true;
            case "jpg" or "jpeg": format = ImageFormat.Jpeg; return true;
            case "webp": format = ImageFormat.WebP; return true;
            case "bmp": format = ImageFormat.Bmp; return true;
            default: format = ImageFormat.Png; return false;
        }
    }
}
