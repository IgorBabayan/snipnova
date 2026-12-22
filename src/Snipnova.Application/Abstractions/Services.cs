using Snipnova.Application.ViewModels;
using Snipnova.Core.Capture;
using Snipnova.Core.Editing;
using Snipnova.Core.Geometry;
using Snipnova.Core.Imaging;
using Snipnova.Core.Input;
using Snipnova.Core.Platform;
using Snipnova.Core.Settings;

namespace Snipnova.Application.Abstractions;

public interface IScreenCaptureService
{
    /// <summary>Takes one snapshot of the desktop area <paramref name="virtualBounds"/> at native resolution.</summary>
    Task<CapturedFrame> CaptureDesktopAsync(ScreenRect virtualBounds, bool includeCursor, CancellationToken cancellationToken);
}

public interface IWindowCaptureService
{
    /// <summary>Captures a single window even when it is covered by others. Returns null when the platform cannot do that.</summary>
    Task<PixelBuffer?> CaptureWindowAsync(WindowInfo window, CancellationToken cancellationToken);
}

public interface IWindowEnumerationService
{
    /// <summary>Visible top-level windows of other applications, ordered top to bottom.</summary>
    IReadOnlyList<WindowInfo> GetVisibleWindows();
    WindowInfo? GetForegroundWindow();
    void Activate(nint handle);
    /// <summary>
    /// Returns the window icon as a small premultiplied BGRA image, or null. Waits for the other process, so it
    /// is called on a background thread and never on the UI thread.
    /// </summary>
    PixelBuffer? GetWindowIcon(nint handle);
    ScreenPoint? GetCursorPosition();
}

public enum HotkeyRegistrationStatus
{
    Registered,
    Conflict,
    Unsupported,
    Invalid,
}

/// <summary>
/// The outcome of registering one shortcut. <see cref="Diagnostic"/> carries what the platform reported,
/// so a refusal can be shown to the user instead of being reduced to "it did not work".
/// </summary>
public readonly record struct HotkeyRegistration(HotkeyRegistrationStatus Status, string Diagnostic = "")
{
    public static readonly HotkeyRegistration Registered = new(HotkeyRegistrationStatus.Registered);
}

public interface IGlobalHotkeyService : IDisposable
{
    /// <summary>Raised on a background thread with the id passed to <see cref="Register"/>.</summary>
    event Action<string>? Pressed;
    HotkeyRegistration Register(string id, HotkeyGesture gesture);
    void UnregisterAll();
}

/// <summary>
/// A system setting that takes a keyboard shortcut for itself. Such a shortcut can still be registered
/// successfully while the system consumes the key before any application sees it, so this is reported
/// separately from a failed registration.
/// </summary>
public interface ISystemShortcutOverride
{
    /// <summary>The shortcut the system is taking, as far as can be detected, or null when nothing is in the way.</summary>
    HotkeyGesture? OverriddenShortcut { get; }

    /// <summary>
    /// The shortcut this platform can hand back to Snipnova, whether or not it currently looks taken.
    /// Detection can be wrong, so the repair is offered for this shortcut either way.
    /// </summary>
    HotkeyGesture? RepairableShortcut { get; }

    /// <summary>The current system setting in plain words, for the diagnostics line. Empty when not applicable.</summary>
    string SystemStatus { get; }

    /// <summary>What the system does with it, and what turning it off means. Empty when nothing is in the way.</summary>
    string Description { get; }

    /// <summary>Turns the system setting off. Returns false when it could not be changed.</summary>
    bool TryDisable();
}

public interface IClipboardService
{
    Task SetImageAsync(PixelBuffer image, CancellationToken cancellationToken);
    Task SetTextAsync(string text, CancellationToken cancellationToken);
}

/// <summary>Renders the capture region of a screenshot together with its annotations into a new image.</summary>
public interface IAnnotationFlattener
{
    /// <summary>
    /// Returns a new image of <paramref name="region"/> with the annotations drawn in. <paramref name="frame"/>
    /// is only read. The result has no layers: what an annotation covers is not part of it.
    /// </summary>
    PixelBuffer Flatten(PixelBuffer frame, ScreenRect region, IReadOnlyList<Annotation> annotations);
}

public interface IFontService
{
    /// <summary>The font families text annotations can use; the first entry is the system default.</summary>
    IReadOnlyList<string> Families { get; }
    /// <summary>The installed family that will actually be used for the given name.</summary>
    string Resolve(string family);
}

/// <summary>Keeps finished screenshots on screen in small always-on-top windows.</summary>
public interface IPinnedScreenshotService
{
    /// <summary>Shows a copy of the image at <paramref name="location"/> (virtual-desktop pixels). The caller keeps ownership of <paramref name="image"/>.</summary>
    void Pin(PixelBuffer image, ScreenPoint? location);
    int Count { get; }
}

public interface IImageEncoderService
{
    void Encode(PixelBuffer image, ImageFormat format, int quality, Stream destination);
}

public interface IScreenshotStorageService
{
    string ResolveDirectory(OutputSettings settings);
    /// <summary>Saves into the configured directory using the file name pattern and returns the path written.</summary>
    Task<string> SaveAsync(PixelBuffer image, OutputSettings settings, DateTime timestamp, CancellationToken cancellationToken);
    /// <summary>Saves to an explicit path chosen by the user; the format follows the file extension.</summary>
    Task<string> SaveAsAsync(PixelBuffer image, string path, OutputSettings settings, CancellationToken cancellationToken);
}

/// <summary>
/// The folder the system itself keeps screenshots in. Only registered where the system defines one; elsewhere the
/// default is a folder inside the user's pictures.
/// </summary>
public interface ISystemScreenshotFolder
{
    /// <summary>Null when the system could not tell. The folder may not exist yet.</summary>
    string? Resolve();
}

public interface IMonitorService
{
    IReadOnlyList<MonitorInfo> GetMonitors();
}

public interface ICaptureOverlayService
{
    /// <summary>Shows the overlay for the session and completes with the user's selection, or null when cancelled.</summary>
    Task<CaptureSelection?> ShowAsync(CaptureOverlayViewModel session, CancellationToken cancellationToken);
}

public interface IPlatformCapabilitiesService
{
    PlatformCapabilities Current { get; }
}

public interface ISettingsService
{
    AppSettings Current { get; }
    string FilePath { get; }
    /// <summary>True when <see cref="Load"/> found a settings file, i.e. this is not the first run.</summary>
    bool HasExistingSettings { get; }
    /// <summary>Raised after settings were modified and persisted.</summary>
    event Action<AppSettings>? Changed;
    void Load();
    Task SaveAsync();
}

public interface INotificationService
{
    /// <summary>Shows a short message. When <paramref name="onClick"/> is given the message is clickable.</summary>
    void Show(string message, string? detail = null, bool isError = false, Action? onClick = null);
}

public interface ISystemTrayService
{
    void SetVisible(bool visible);
}

/// <summary>
/// Tells where the menu of the tray icon belongs. Only registered where the application draws that menu itself
/// (Windows); elsewhere the desktop draws and places it.
/// </summary>
public interface ITrayMenuPlacementService
{
    /// <summary>The tray icon and the work area of its monitor, or null when neither the icon nor the pointer can be found.</summary>
    TrayMenuAnchor? Locate();

    /// <summary>The bounds of a native window in physical pixels, or null when it cannot be measured.</summary>
    ScreenRect? GetWindowBounds(nint window);
}

public interface IAutoStartService
{
    bool IsEnabled();
    void SetEnabled(bool enabled);
}

public interface IDialogService
{
    Task<string?> PickSaveFileAsync(string suggestedFileName, ImageFormat format, string? startDirectory);
    Task<string?> PickFolderAsync(string? startDirectory);
}

public interface IShellService
{
    void OpenFolder(string path);
    void OpenUrl(string url);
    /// <summary>Opens a file with the application the system associates with it.</summary>
    void OpenFile(string path);
}

public interface ISettingsWindowService
{
    void Show();
}
