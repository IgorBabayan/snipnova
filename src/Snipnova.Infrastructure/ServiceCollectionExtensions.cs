using Microsoft.Extensions.DependencyInjection;
using Snipnova.Application.Abstractions;
using Snipnova.Infrastructure.Imaging;
using Snipnova.Infrastructure.Settings;
using Snipnova.Infrastructure.Shell;
using Snipnova.Infrastructure.Storage;

namespace Snipnova.Infrastructure;

public static class ServiceCollectionExtensions
{
    public static IServiceCollection AddSnipnovaInfrastructure(this IServiceCollection services) => services
        .AddSingleton<ISettingsService>(_ => new JsonSettingsService())
        .AddSingleton<IImageEncoderService, SkiaImageEncoderService>()
        .AddSingleton<IScreenshotStorageService>(sp => new ScreenshotStorageService(sp.GetRequiredService<IImageEncoderService>()))
        .AddSingleton<IShellService, ShellService>()
        .AddSingleton(TimeProvider.System);
}
