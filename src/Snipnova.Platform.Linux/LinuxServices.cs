using Microsoft.Extensions.DependencyInjection;
using Snipnova.Application.Abstractions;
using Snipnova.Core.Capture;
using Snipnova.Core.Geometry;
using Snipnova.Core.Imaging;
using Snipnova.Core.Input;
using Snipnova.Core.Platform;
using Snipnova.Platform.Linux.Portal;
using Snipnova.Platform.Linux.X11;

namespace Snipnova.Platform.Linux;

public sealed class LinuxAutoStartService : IAutoStartService
{
    private static string FilePath
    {
        get
        {
            var config = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData, Environment.SpecialFolderOption.DoNotVerify);
            return Path.Combine(config, "autostart", LinuxDesktopEntry.FileName);
        }
    }

    public bool IsEnabled() => File.Exists(FilePath);

    public void SetEnabled(bool enabled)
    {
        var path = FilePath;
        if (!enabled)
        {
            File.Delete(path);
            return;
        }

        // An AppImage is mounted at a different path on every start; APPIMAGE points at the real file.
        var executable = Environment.GetEnvironmentVariable("APPIMAGE") is { Length: > 0 } appImage ? appImage : Environment.ProcessPath;
        if (executable is null) return;
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, LinuxDesktopEntry.Build(executable));
    }
}

/// <summary>Used where the session (Wayland) gives applications no access to other windows. Reports nothing rather than guessing.</summary>
internal sealed class UnavailableWindowService : IWindowEnumerationService, IWindowCaptureService
{
    public IReadOnlyList<WindowInfo> GetVisibleWindows() => [];
    public WindowInfo? GetForegroundWindow() => null;
    public void Activate(nint handle) { }
    public PixelBuffer? GetWindowIcon(nint handle) => null;
    public ScreenPoint? GetCursorPosition() => null;
    public Task<PixelBuffer?> CaptureWindowAsync(WindowInfo window, CancellationToken cancellationToken) => Task.FromResult<PixelBuffer?>(null);
}

internal sealed class UnavailableHotkeyService : IGlobalHotkeyService
{
    public event Action<string>? Pressed { add { } remove { } }
    public HotkeyRegistration Register(string id, HotkeyGesture gesture) =>
        new(HotkeyRegistrationStatus.Unsupported, "This session does not let applications register global shortcuts.");
    public void UnregisterAll() { }
    public void Dispose() { }
}

internal sealed class UnavailableScreenCaptureService(string reason) : IScreenCaptureService
{
    public Task<CapturedFrame> CaptureDesktopAsync(ScreenRect virtualBounds, bool includeCursor, CancellationToken cancellationToken) =>
        Task.FromException<CapturedFrame>(new NotSupportedException(reason));
}

internal sealed class LinuxCapabilitiesService(PlatformCapabilities capabilities) : IPlatformCapabilitiesService
{
    public PlatformCapabilities Current { get; } = capabilities;
}

public static class LinuxServiceCollectionExtensions
{
    public static IServiceCollection AddSnipnovaLinux(this IServiceCollection services)
    {
        var session = LinuxSession.Detect(Environment.GetEnvironmentVariable);
        services.AddSingleton<IAutoStartService, LinuxAutoStartService>();

        switch (session.Type)
        {
            case LinuxSessionType.X11:
                services
                    .AddSingleton<X11WindowService>()
                    .AddSingleton<IWindowEnumerationService>(sp => sp.GetRequiredService<X11WindowService>())
                    .AddSingleton<IWindowCaptureService>(sp => sp.GetRequiredService<X11WindowService>())
                    .AddSingleton<IScreenCaptureService, X11ScreenCaptureService>()
                    .AddSingleton<IGlobalHotkeyService, X11HotkeyService>()
                    .AddSingleton<IPlatformCapabilitiesService>(sp =>
                        new LinuxCapabilitiesService(PlatformCapabilities.ForLinux(session, sp.GetRequiredService<X11WindowService>().HasCompositingManager())));
                break;

            case LinuxSessionType.Wayland:
                services
                    .AddSingleton<UnavailableWindowService>()
                    .AddSingleton<IWindowEnumerationService>(sp => sp.GetRequiredService<UnavailableWindowService>())
                    .AddSingleton<IWindowCaptureService>(sp => sp.GetRequiredService<UnavailableWindowService>())
                    .AddSingleton<IScreenCaptureService, PortalScreenCaptureService>()
                    .AddSingleton<IGlobalHotkeyService, UnavailableHotkeyService>()
                    .AddSingleton<IPlatformCapabilitiesService>(new LinuxCapabilitiesService(PlatformCapabilities.ForLinux(session)));
                break;

            default:
                var caps = PlatformCapabilities.ForLinux(session);
                services
                    .AddSingleton<UnavailableWindowService>()
                    .AddSingleton<IWindowEnumerationService>(sp => sp.GetRequiredService<UnavailableWindowService>())
                    .AddSingleton<IWindowCaptureService>(sp => sp.GetRequiredService<UnavailableWindowService>())
                    .AddSingleton<IScreenCaptureService>(new UnavailableScreenCaptureService(caps.CaptureGuidance))
                    .AddSingleton<IGlobalHotkeyService, UnavailableHotkeyService>()
                    .AddSingleton<IPlatformCapabilitiesService>(new LinuxCapabilitiesService(caps));
                break;
        }

        return services;
    }
}
