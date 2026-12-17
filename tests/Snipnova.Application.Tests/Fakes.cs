using Snipnova.Application.Abstractions;
using Snipnova.Application.ViewModels;
using Snipnova.Core.Capture;
using Snipnova.Core.Editing;
using Snipnova.Core.Geometry;
using Snipnova.Core.Imaging;
using Snipnova.Core.Input;
using Snipnova.Core.Platform;
using Snipnova.Core.Settings;

namespace Snipnova.Application.Tests;

internal sealed class FakeClipboard : IClipboardService
{
    public List<(int Width, int Height)> Images { get; } = [];
    public Exception? Failure { get; set; }

    public Task SetImageAsync(PixelBuffer image, CancellationToken cancellationToken)
    {
        if (Failure is not null) return Task.FromException(Failure);
        Images.Add((image.Width, image.Height));
        return Task.CompletedTask;
    }

    public List<string> Texts { get; } = [];

    public Task SetTextAsync(string text, CancellationToken cancellationToken)
    {
        Texts.Add(text);
        return Task.CompletedTask;
    }
}

internal sealed class FakePins : IPinnedScreenshotService
{
    public List<(int Width, int Height, ScreenPoint? Location)> Pinned { get; } = [];
    public int Count => Pinned.Count;
    public void Pin(PixelBuffer image, ScreenPoint? location) => Pinned.Add((image.Width, image.Height, location));
}

internal sealed class FakeFonts : IFontService
{
    public IReadOnlyList<string> Families { get; } = [TextAnnotation.DefaultFontFamily];
    public string Resolve(string family) => family;
}

internal sealed class FakeStorage : IScreenshotStorageService
{
    public List<string> Saved { get; } = [];
    public Exception? Failure { get; set; }

    public string ResolveDirectory(OutputSettings settings) => settings.Directory ?? "/pictures/Screenshot";

    public Task<string> SaveAsync(PixelBuffer image, OutputSettings settings, DateTime timestamp, CancellationToken cancellationToken)
    {
        if (Failure is not null) return Task.FromException<string>(Failure);
        var path = $"{ResolveDirectory(settings)}/auto{settings.Format.Extension()}";
        Saved.Add(path);
        return Task.FromResult(path);
    }

    public Task<string> SaveAsAsync(PixelBuffer image, string path, OutputSettings settings, CancellationToken cancellationToken)
    {
        Saved.Add(path);
        return Task.FromResult(path);
    }
}

internal sealed class FakeDialogs : IDialogService
{
    public string? SavePath { get; set; }
    public string? Folder { get; set; }
    public string? LastSuggestedName { get; private set; }

    public Task<string?> PickSaveFileAsync(string suggestedFileName, ImageFormat format, string? startDirectory)
    {
        LastSuggestedName = suggestedFileName;
        return Task.FromResult(SavePath);
    }

    public Task<string?> PickFolderAsync(string? startDirectory) => Task.FromResult(Folder);
}

internal sealed class FakeSettings : ISettingsService
{
    public AppSettings Current { get; set; } = new();
    public string FilePath => "/config/settings.json";
    public bool HasExistingSettings { get; set; } = true;
    public int SaveCount { get; private set; }
    public event Action<AppSettings>? Changed;
    public void Load() { }

    public Task SaveAsync()
    {
        SaveCount++;
        Changed?.Invoke(Current);
        return Task.CompletedTask;
    }
}

internal sealed class FakeCapabilities(PlatformCapabilities capabilities) : IPlatformCapabilitiesService
{
    public PlatformCapabilities Current { get; set; } = capabilities;
}

internal sealed class FakeNotifications : INotificationService
{
    public List<(string Message, string? Detail)> Shown { get; } = [];
    public List<string> Errors { get; } = [];
    public Action? LastAction { get; private set; }

    public void Show(string message, string? detail = null, bool isError = false, Action? onClick = null)
    {
        Shown.Add((message, detail));
        if (isError) Errors.Add(message);
        LastAction = onClick;
    }
}

internal sealed class FakeMonitors(params MonitorInfo[] monitors) : IMonitorService
{
    public IReadOnlyList<MonitorInfo> GetMonitors() => monitors;
}

internal sealed class FakeScreenCapture : IScreenCaptureService
{
    public int Calls { get; private set; }
    public bool LastIncludeCursor { get; private set; }

    public Task<CapturedFrame> CaptureDesktopAsync(ScreenRect virtualBounds, bool includeCursor, CancellationToken cancellationToken)
    {
        Calls++;
        LastIncludeCursor = includeCursor;
        return Task.FromResult(new CapturedFrame(PixelBuffer.Allocate(virtualBounds.Width, virtualBounds.Height, isOpaque: true), virtualBounds));
    }
}

internal sealed class FakeWindows : IWindowEnumerationService, IWindowCaptureService
{
    public List<WindowInfo> Windows { get; } = [];
    public WindowInfo? Foreground { get; set; }
    public ScreenPoint? Cursor { get; set; }
    public List<nint> Activated { get; } = [];
    public List<nint> NativeCaptures { get; } = [];
    public (int Width, int Height)? NativeResult { get; set; }

    public IReadOnlyList<WindowInfo> GetVisibleWindows() => Windows;
    public WindowInfo? GetForegroundWindow() => Foreground;
    public void Activate(nint handle) => Activated.Add(handle);
    public PixelBuffer? GetWindowIcon(nint handle) => null;
    public ScreenPoint? GetCursorPosition() => Cursor;

    public Task<PixelBuffer?> CaptureWindowAsync(WindowInfo window, CancellationToken cancellationToken)
    {
        NativeCaptures.Add(window.Handle);
        return Task.FromResult(NativeResult is { } size ? PixelBuffer.Allocate(size.Width, size.Height, isOpaque: true) : null);
    }
}

/// <summary>Drives the overlay session the way a user would instead of showing windows.</summary>
internal sealed class FakeOverlay(Action<CaptureOverlayViewModel> interact) : ICaptureOverlayService
{
    public int Shown { get; private set; }
    public CaptureOverlayViewModel? LastSession { get; private set; }

    public Task<CaptureSelection?> ShowAsync(CaptureOverlayViewModel session, CancellationToken cancellationToken)
    {
        Shown++;
        LastSession = session;
        interact(session);
        return session.Completion;
    }
}

internal sealed class FakeHotkeys : IGlobalHotkeyService
{
    public Dictionary<string, HotkeyGesture> Registered { get; } = [];
    public HashSet<HotkeyGesture> Taken { get; } = [];
    public int UnregisterCalls { get; private set; }
    public event Action<string>? Pressed;

    public HotkeyRegistration Register(string id, HotkeyGesture gesture)
    {
        if (Taken.Contains(gesture)) return new HotkeyRegistration(HotkeyRegistrationStatus.Conflict, "taken by another application");
        Registered[id] = gesture;
        return HotkeyRegistration.Registered;
    }

    public void UnregisterAll()
    {
        UnregisterCalls++;
        Registered.Clear();
    }

    public void Press(string id) => Pressed?.Invoke(id);
    public void Dispose() { }
}

internal sealed class FakeSystemOverride(string? gesture = null, string? repairable = null) : ISystemShortcutOverride
{
    public HotkeyGesture? OverriddenShortcut { get; private set; } = gesture is null ? null : HotkeyGesture.Parse(gesture);
    public HotkeyGesture? RepairableShortcut { get; } =
        repairable is not null ? HotkeyGesture.Parse(repairable) : gesture is not null ? HotkeyGesture.Parse(gesture) : null;
    public string SystemStatus => RepairableShortcut is null ? "" : "the system may be using this shortcut";
    public string Description => "The system is using this shortcut.";
    public bool CanDisable { get; set; } = true;
    public int DisableCalls { get; private set; }

    public bool TryDisable()
    {
        DisableCalls++;
        if (!CanDisable) return false;
        OverriddenShortcut = null;
        return true;
    }
}

internal sealed class FakeAutoStart : IAutoStartService
{
    public bool Enabled { get; set; }
    public bool IsEnabled() => Enabled;
    public void SetEnabled(bool enabled) => Enabled = enabled;
}

internal sealed class FakeShell : IShellService
{
    public List<string> Opened { get; } = [];
    public void OpenFolder(string path) => Opened.Add(path);
    public void OpenUrl(string url) => Opened.Add(url);
    public void OpenFile(string path) => Opened.Add(path);
}

internal sealed class FixedTime(DateTimeOffset now) : TimeProvider
{
    public override DateTimeOffset GetUtcNow() => now;
    public override TimeZoneInfo LocalTimeZone => TimeZoneInfo.Utc;
}
