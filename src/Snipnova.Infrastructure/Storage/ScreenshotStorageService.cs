using Snipnova.Application.Abstractions;
using Snipnova.Core.Imaging;
using Snipnova.Core.Settings;
using Snipnova.Core.Storage;

namespace Snipnova.Infrastructure.Storage;

public sealed class ScreenshotStorageService(
    IImageEncoderService encoder, Func<string>? picturesDirectory = null, ISystemScreenshotFolder? systemFolder = null) : IScreenshotStorageService
{
    public const string DefaultFolderName = "Screenshot";

    private readonly Func<string> _picturesDirectory = picturesDirectory ?? ResolvePicturesDirectory;

    public string ResolveDirectory(OutputSettings settings) =>
        string.IsNullOrWhiteSpace(settings.Directory)
            ? systemFolder?.Resolve() ?? Path.Combine(_picturesDirectory(), DefaultFolderName)
            : Environment.ExpandEnvironmentVariables(settings.Directory);

    public Task<string> SaveAsync(PixelBuffer image, OutputSettings settings, DateTime timestamp, CancellationToken cancellationToken)
    {
        var directory = ResolveDirectory(settings);
        var name = FilenamePattern.Format(settings.FilenamePattern, timestamp);
        var extension = settings.Format.Extension();
        var format = settings.Format;
        var quality = settings.Quality;

        return Task.Run(() =>
        {
            Directory.CreateDirectory(directory);
            for (var attempt = 1; ; attempt++)
            {
                cancellationToken.ThrowIfCancellationRequested();
                var path = FileCollisionResolver.Resolve(directory, name, extension, File.Exists, attempt);
                FileStream stream;
                try
                {
                    // CreateNew makes the collision check atomic: a file that appeared meanwhile is never overwritten.
                    stream = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None, 1 << 16);
                }
                catch (IOException) when (File.Exists(path) && attempt < 1000)
                {
                    continue;
                }

                Write(image, format, quality, stream, path);
                return path;
            }
        }, cancellationToken);
    }

    public Task<string> SaveAsAsync(PixelBuffer image, string path, OutputSettings settings, CancellationToken cancellationToken)
    {
        if (!ImageFormatExtensions.TryFromExtension(Path.GetExtension(path), out var format))
        {
            format = settings.Format;
            path += format.Extension();
        }

        var quality = settings.Quality;
        return Task.Run(() =>
        {
            if (Path.GetDirectoryName(path) is { Length: > 0 } directory) Directory.CreateDirectory(directory);
            // The user confirmed this exact path in a Save As dialog, so replacing is intended here.
            Write(image, format, quality, new FileStream(path, FileMode.Create, FileAccess.Write, FileShare.None, 1 << 16), path);
            return path;
        }, cancellationToken);
    }

    private void Write(PixelBuffer image, ImageFormat format, int quality, FileStream stream, string path)
    {
        try
        {
            using (stream) encoder.Encode(image, format, quality, stream);
        }
        catch
        {
            try { File.Delete(path); } catch (IOException) { }
            throw;
        }
    }

    /// <summary>
    /// Known-folder lookup: FOLDERID_Pictures on Windows, XDG_PICTURES_DIR (user-dirs.dirs) on Linux,
    /// falling back to ~/Pictures when the desktop does not define one.
    /// </summary>
    private static string ResolvePicturesDirectory()
    {
        var pictures = Environment.GetFolderPath(Environment.SpecialFolder.MyPictures, Environment.SpecialFolderOption.DoNotVerify);
        if (!string.IsNullOrEmpty(pictures)) return pictures;
        return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Pictures");
    }
}
