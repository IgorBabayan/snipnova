using Microsoft.Extensions.DependencyInjection;
using Microsoft.Win32;
using Snipnova.Application.Abstractions;
using Snipnova.Core.Platform;

namespace Snipnova.Platform.Windows;

public sealed class WindowsAutoStartService : IAutoStartService
{
    private const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string ValueName = "Snipnova";

    public bool IsEnabled()
    {
        using var key = Registry.CurrentUser.OpenSubKey(RunKey);
        return key?.GetValue(ValueName) is string command && command.Contains(Environment.ProcessPath ?? "\0", StringComparison.OrdinalIgnoreCase);
    }

    public void SetEnabled(bool enabled)
    {
        using var key = Registry.CurrentUser.CreateSubKey(RunKey);
        if (enabled && Environment.ProcessPath is { } path) key.SetValue(ValueName, $"\"{path}\" --background");
        else key.DeleteValue(ValueName, throwOnMissingValue: false);
    }
}

public sealed class WindowsCapabilitiesService : IPlatformCapabilitiesService
{
    public PlatformCapabilities Current { get; } = Create(WindowsHotkeyService.IsPrintScreenBoundToSnippingTool());

    public static PlatformCapabilities Create(bool printScreenOpensSnippingTool)
    {
        var caps = PlatformCapabilities.ForWindows();
        return printScreenOpensSnippingTool
            ? caps with { HotkeyGuidance = "Windows currently opens Snipping Tool on Print Screen. " + caps.HotkeyGuidance }
            : caps;
    }
}

public static class WindowsServiceCollectionExtensions
{
    public static IServiceCollection AddSnipnovaWindows(this IServiceCollection services) => services
        .AddSingleton<IPlatformCapabilitiesService, WindowsCapabilitiesService>()
        .AddSingleton<IScreenCaptureService, WindowsScreenCaptureService>()
        .AddSingleton<WindowsWindowService>()
        .AddSingleton<IWindowEnumerationService>(sp => sp.GetRequiredService<WindowsWindowService>())
        .AddSingleton<IWindowCaptureService>(sp => sp.GetRequiredService<WindowsWindowService>())
        .AddSingleton<IGlobalHotkeyService, WindowsHotkeyService>()
        .AddSingleton<IAutoStartService, WindowsAutoStartService>();
}
