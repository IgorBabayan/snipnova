using Microsoft.Extensions.DependencyInjection;
using Snipnova.Application.Abstractions;
using Snipnova.Infrastructure.Editing;
using Snipnova.Infrastructure.Imaging;
using Snipnova.Infrastructure.Settings;
using Snipnova.Infrastructure.Shell;
using Snipnova.Infrastructure.Storage;

namespace Snipnova.Infrastructure;

/// <summary>Used where no system setting competes with Snipnova's shortcuts.</summary>
public sealed class NoSystemShortcutOverride : ISystemShortcutOverride
{
    public Core.Input.HotkeyGesture? OverriddenShortcut => null;
    public Core.Input.HotkeyGesture? RepairableShortcut => null;
    public string SystemStatus => "";
    public string Description => "";
    public bool TryDisable() => false;
}

public static class ServiceCollectionExtensions
{
    public static IServiceCollection AddSnipnovaInfrastructure(this IServiceCollection services) => services
        .AddSingleton<ISettingsService>(_ => new JsonSettingsService())
        .AddSingleton<IImageEncoderService, SkiaImageEncoderService>()
        .AddSingleton<IScreenshotStorageService>(sp => new ScreenshotStorageService(
            sp.GetRequiredService<IImageEncoderService>(), systemFolder: sp.GetService<ISystemScreenshotFolder>()))
        .AddSingleton<IShellService, ShellService>()
        .AddSingleton<IAnnotationFlattener, SkiaAnnotationFlattener>()
        .AddSingleton<IFontService, SkiaFontService>()
        .AddSingleton<Core.Editing.ITextMeasurer, SkiaTextMeasurer>()
        .AddSingleton(TimeProvider.System)
        // Platform registrations run afterwards and replace this where a system setting can get in the way.
        .AddSingleton<ISystemShortcutOverride, NoSystemShortcutOverride>();
}
