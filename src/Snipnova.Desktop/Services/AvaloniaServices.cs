using Avalonia;
using Avalonia.Controls;
using Avalonia.Input.Platform;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using SkiaSharp;
using Snipnova.Application.Abstractions;
using Snipnova.Core.Capture;
using Snipnova.Core.Geometry;
using Snipnova.Core.Imaging;
using Snipnova.Core.Input;
using Snipnova.Core.Settings;
using Snipnova.Desktop.Views;
using Snipnova.Infrastructure.Editing;

namespace Snipnova.Desktop.Services;

/// <summary>
/// A window that is never shown. It gives services access to screens, the clipboard and file dialogs
/// while no visible Snipnova window exists.
/// </summary>
public sealed class HostWindowProvider
{
    private Window? _window;

    public Window Window => _window ??= new Window { ShowInTaskbar = false, WindowDecorations = WindowDecorations.None, Width = 1, Height = 1 };

    /// <summary>The settings window while it is open; dialogs should be parented to it.</summary>
    public Window? ActiveWindow { get; set; }

    public TopLevel DialogOwner => ActiveWindow ?? Window;
}

public sealed class AvaloniaMonitorService(HostWindowProvider host) : IMonitorService
{
    public IReadOnlyList<MonitorInfo> GetMonitors()
    {
        var screens = host.Window.Screens.All;
        var result = new MonitorInfo[screens.Count];
        for (var i = 0; i < result.Length; i++)
        {
            var s = screens[i];
            result[i] = new MonitorInfo(i, s.DisplayName ?? $"Display {i + 1}",
                new ScreenRect(s.Bounds.X, s.Bounds.Y, s.Bounds.Width, s.Bounds.Height), s.Scaling, s.IsPrimary);
        }

        return result;
    }
}

internal static class PixelBufferExtensions
{
    /// <summary>Creates an Avalonia bitmap from a region of the buffer with a single copy.</summary>
    public static unsafe Bitmap ToBitmap(this PixelBuffer buffer, ScreenRect? region = null)
    {
        var r = (region ?? new ScreenRect(0, 0, buffer.Width, buffer.Height)).Intersect(new ScreenRect(0, 0, buffer.Width, buffer.Height));
        var start = (byte*)buffer.Pointer + (long)r.Y * buffer.Stride + (long)r.X * 4;
        return new Bitmap(PixelFormats.Bgra8888, buffer.IsOpaque ? AlphaFormat.Opaque : AlphaFormat.Premul,
            (nint)start, new PixelSize(r.Width, r.Height), new Vector(96, 96), buffer.Stride);
    }
}

public sealed class AvaloniaClipboardService(HostWindowProvider host) : IClipboardService
{
    // X11 clipboards are served on demand by their owner, so the image must stay alive until it is replaced.
    private Bitmap? _held;

    public async Task SetImageAsync(PixelBuffer image, CancellationToken cancellationToken)
    {
        // Copy the pixels while the caller still owns the buffer; the rest can run later on the UI thread.
        var bitmap = image.ToBitmap();
        await Dispatcher.UIThread.InvokeAsync(async () =>
        {
            var clipboard = host.Window.Clipboard ?? throw new InvalidOperationException("The clipboard is not available.");
            await clipboard.SetBitmapAsync(bitmap);
            var previous = _held;
            _held = bitmap;
            previous?.Dispose();

            if (OperatingSystem.IsWindows())
            {
                // Hand the data over to the system so nothing is retained in this process.
                await clipboard.FlushAsync();
                _held = null;
                bitmap.Dispose();
            }
        });
    }

    public Task SetTextAsync(string text, CancellationToken cancellationToken) =>
        Dispatcher.UIThread.InvokeAsync(async () =>
        {
            var clipboard = host.Window.Clipboard ?? throw new InvalidOperationException("The clipboard is not available.");
            await clipboard.SetTextAsync(text);
        });
}

/// <summary>Shows finished screenshots in floating always-on-top windows and keeps track of them until they are closed.</summary>
public sealed class PinnedScreenshotService(IServiceProvider services, ISettingsService settings) : IPinnedScreenshotService
{
    private readonly List<PinnedWindow> _windows = [];

    public int Count => _windows.Count;

    public void Pin(PixelBuffer image, ScreenPoint? location)
    {
        // The caller disposes its image right after this call, so the window gets its own copy.
        var copy = image.Crop(new ScreenRect(0, 0, image.Width, image.Height));
        Dispatcher.UIThread.Post(() =>
        {
            var window = new PinnedWindow(
                copy, location, new ShortcutManager(settings.Current.Shortcuts.Custom),
                (Snipnova.Application.Capture.CaptureOutputPipeline)services.GetService(typeof(Snipnova.Application.Capture.CaptureOutputPipeline))!,
                (INotificationService)services.GetService(typeof(INotificationService))!, settings);
            _windows.Add(window);
            window.Closed += (_, _) => _windows.Remove(window);
            window.Show();
        });
    }
}

public sealed class AvaloniaDialogService(HostWindowProvider host) : IDialogService
{
    public Task<string?> PickSaveFileAsync(string suggestedFileName, ImageFormat format, string? startDirectory) =>
        Dispatcher.UIThread.InvokeAsync(async () =>
        {
            var provider = host.DialogOwner.StorageProvider;
            var file = await provider.SaveFilePickerAsync(new FilePickerSaveOptions
            {
                Title = "Save screenshot",
                SuggestedFileName = suggestedFileName,
                DefaultExtension = format.Extension().TrimStart('.'),
                SuggestedStartLocation = await TryGetFolderAsync(provider, startDirectory),
                FileTypeChoices =
                [
                    new FilePickerFileType("PNG image") { Patterns = ["*.png"] },
                    new FilePickerFileType("JPEG image") { Patterns = ["*.jpg", "*.jpeg"] },
                    new FilePickerFileType("WebP image") { Patterns = ["*.webp"] },
                    new FilePickerFileType("Bitmap image") { Patterns = ["*.bmp"] },
                ],
            });
            return file?.TryGetLocalPath();
        });

    public Task<string?> PickFolderAsync(string? startDirectory) =>
        Dispatcher.UIThread.InvokeAsync(async () =>
        {
            var provider = host.DialogOwner.StorageProvider;
            var folders = await provider.OpenFolderPickerAsync(new FolderPickerOpenOptions
            {
                Title = "Choose the screenshot folder",
                AllowMultiple = false,
                SuggestedStartLocation = await TryGetFolderAsync(provider, startDirectory),
            });
            return folders.Count > 0 ? folders[0].TryGetLocalPath() : null;
        });

    private static async Task<IStorageFolder?> TryGetFolderAsync(IStorageProvider provider, string? path)
    {
        if (string.IsNullOrEmpty(path) || !Directory.Exists(path)) return null;
        try { return await provider.TryGetFolderFromPathAsync(path); }
        catch (Exception) { return null; }
    }
}

/// <summary>Shows one toast at a time; a newer message replaces the visible one.</summary>
public sealed class ToastNotificationService : INotificationService
{
    private static readonly TimeSpan Lifetime = TimeSpan.FromSeconds(2.4);
    private static readonly TimeSpan ErrorLifetime = TimeSpan.FromSeconds(6);
    private ToastWindow? _current;
    private DispatcherTimer? _timer;

    public void Show(string message, string? detail = null, bool isError = false, Action? onClick = null) => Dispatcher.UIThread.Post(() =>
    {
        _timer?.Stop();
        _current?.Close();
        var toast = _current = new ToastWindow(message, detail, isError, onClick);
        toast.Closed += (_, _) =>
        {
            if (ReferenceEquals(_current, toast)) _current = null;
        };
        toast.MoveToCorner();
        toast.Show();

        _timer = new DispatcherTimer(isError ? ErrorLifetime : Lifetime, DispatcherPriority.Background, (_, _) =>
        {
            _timer?.Stop();
            _timer = null;
            toast.Close();
        });
        _timer.Start();
    });
}

public sealed class CaptureOverlayService(IWindowEnumerationService windows) : ICaptureOverlayService
{
    public async Task<Core.Capture.CaptureSelection?> ShowAsync(Snipnova.Application.ViewModels.CaptureOverlayViewModel session, CancellationToken cancellationToken)
    {
        var overlays = new List<OverlayWindow>(session.Monitors.Count);
        var bitmaps = new List<Bitmap>(session.Monitors.Count);
        var icons = new Dictionary<nint, Bitmap?>();

        Bitmap? IconFor(nint handle)
        {
            if (icons.TryGetValue(handle, out var cached)) return cached;
            Bitmap? icon = null;
            try
            {
                using var pixels = windows.GetWindowIcon(handle);
                icon = pixels?.ToBitmap();
            }
            catch (Exception)
            {
                // An icon is decoration; a window without one is still capturable.
            }

            return icons[handle] = icon;
        }

        // One renderer and one image of the frozen desktop serve every monitor's window. The image wraps the
        // frame's pixels without copying them; both are released before the frame is.
        var renderer = new SkiaAnnotationRenderer();
        var frame = session.Frame.Pixels;
        using var pixmap = new SKPixmap(
            new SKImageInfo(frame.Width, frame.Height, SKColorType.Bgra8888, frame.IsOpaque ? SKAlphaType.Opaque : SKAlphaType.Premul),
            frame.Pointer, frame.Stride);
        var source = SKImage.FromPixels(pixmap);

        await using var registration = cancellationToken.Register(session.Cancel);
        try
        {
            foreach (var monitor in session.Monitors)
            {
                if (monitor.FrameRect.IsEmpty) continue;
                var bitmap = session.Frame.Pixels.ToBitmap(monitor.FrameRect);
                bitmaps.Add(bitmap);
                var window = new OverlayWindow(session, monitor, bitmap, IconFor, windows.Activate, renderer, source);
                // Closing a window by other means (Alt+F4, the window manager) cancels the session.
                window.Closed += (_, _) => session.Cancel();
                overlays.Add(window);
            }

            // Show the toolbar window last so it ends up focused.
            foreach (var window in overlays.OrderBy(w => w.ShowActivated)) window.Show();
            return await session.Completion;
        }
        finally
        {
            foreach (var window in overlays) window.Close();
            foreach (var bitmap in bitmaps) bitmap.Dispose();
            foreach (var icon in icons.Values) icon?.Dispose();
            // A frame that is still being composed may be using these; the renderer ignores calls after disposal,
            // and the image is only released once the render thread is done with the windows that were just closed.
            renderer.Dispose();
            Dispatcher.UIThread.Post(source.Dispose, DispatcherPriority.Background);
        }
    }
}
