using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Snipnova.Application.Abstractions;
using Snipnova.Application.Capture;
using Snipnova.Application.Hotkeys;
using Snipnova.Desktop.Services;
using Snipnova.Infrastructure;
using Snipnova.Infrastructure.Ipc;
using Snipnova.Platform.Linux;
using Snipnova.Platform.Windows;

namespace Snipnova.Desktop;

public sealed class App : Avalonia.Application
{
    private ServiceProvider? _services;

    /// <summary>Set by <see cref="Program"/> before the application starts.</summary>
    public static SingleInstanceService? Instance { get; set; }

    public override void Initialize() => AvaloniaXamlLoader.Load(this);

    public override void OnFrameworkInitializationCompleted()
    {
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            _services = ConfigureServices();
            _services.GetRequiredService<ISettingsService>().Load();
            _services.GetRequiredService<AppController>().Start(desktop.Args ?? []);
            desktop.Exit += (_, _) => _services.Dispose();
        }

        base.OnFrameworkInitializationCompleted();
    }

    private static ServiceProvider ConfigureServices()
    {
        var services = new ServiceCollection();
        services.AddSnipnovaInfrastructure();

        if (OperatingSystem.IsWindows()) services.AddSnipnovaWindows();
        else if (OperatingSystem.IsLinux()) services.AddSnipnovaLinux();
        else throw new PlatformNotSupportedException("Snipnova supports Windows and Linux.");

        services
            .AddSingleton(Instance ?? new SingleInstanceService())
            .AddSingleton<HostWindowProvider>()
            .AddSingleton<IClipboardService, AvaloniaClipboardService>()
            .AddSingleton<IDialogService, AvaloniaDialogService>()
            .AddSingleton<INotificationService, ToastNotificationService>()
            .AddSingleton<ICaptureOverlayService, CaptureOverlayService>()
            .AddSingleton<IPinnedScreenshotService, PinnedScreenshotService>()
            .AddSingleton<ISettingsWindowService, SettingsWindowService>()
            .AddSingleton<ISystemTrayService, SystemTrayService>()
            .AddSingleton<CaptureOutputPipeline>()
            .AddSingleton<CaptureCoordinator>()
            .AddSingleton<HotkeyManager>()
            .AddSingleton<AppController>();

        // Windows reads its monitors natively; everywhere else the windowing toolkit is asked.
        services.TryAddSingleton<IMonitorService, AvaloniaMonitorService>();

        return services.BuildServiceProvider();
    }
}
