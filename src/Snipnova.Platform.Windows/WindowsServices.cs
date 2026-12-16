using Microsoft.Extensions.DependencyInjection;
using Microsoft.Win32;
using Snipnova.Application.Abstractions;
using Snipnova.Core.Input;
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

/// <summary>
/// Windows 11 can open Snipping Tool on Print Screen. The option is on by default, and while it is on the
/// shell consumes the key: RegisterHotKey still succeeds, but Snipnova never receives WM_HOTKEY.
/// </summary>
public sealed class WindowsPrintScreenOverride : ISystemShortcutOverride
{
    private const string KeyboardKey = @"Control Panel\Keyboard";
    private const string ValueName = "PrintScreenKeyForSnippingEnabled";

    public HotkeyGesture? OverriddenShortcut =>
        WindowsHotkeyService.IsPrintScreenBoundToSnippingTool() ? HotkeyGesture.Parse("PrintScreen") : null;

    public string Description =>
        "Windows opens Snipping Tool when Print Screen is pressed, so Snipnova never receives the key. " +
        "Turn off \"Use the Print screen key to open screen capture\" in Windows Settings > Accessibility > Keyboard, " +
        "or choose a different shortcut here.";

    public bool TryDisable()
    {
        try
        {
            using var key = Registry.CurrentUser.CreateSubKey(KeyboardKey);
            key.SetValue(ValueName, 0, RegistryValueKind.DWord);
            return true;
        }
        catch (Exception ex) when (ex is System.Security.SecurityException or UnauthorizedAccessException or IOException)
        {
            return false;
        }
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
        .AddSingleton<IAutoStartService, WindowsAutoStartService>()
        .AddSingleton<ISystemShortcutOverride, WindowsPrintScreenOverride>();
}
