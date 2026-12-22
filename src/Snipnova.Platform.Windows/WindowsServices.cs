using System.Runtime.InteropServices;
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

    /// <summary>The option shipped on by default with Windows 11 22H2. On Windows 10 it exists but defaults to off.</summary>
    private const int FirstBuildOnByDefault = 22621;

    /// <summary>The stored setting, or null when Windows has never written it.</summary>
    public static bool? ReadSetting()
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(KeyboardKey);
            return key?.GetValue(ValueName) is int value ? value != 0 : null;
        }
        catch (Exception ex) when (ex is System.Security.SecurityException or UnauthorizedAccessException or IOException)
        {
            return null;
        }
    }

    public static bool IsEnabled() => ReadSetting() ?? Environment.OSVersion.Version.Build >= FirstBuildOnByDefault;

    public HotkeyGesture? OverriddenShortcut => IsEnabled() ? HotkeyGesture.Parse("PrintScreen") : null;

    public HotkeyGesture? RepairableShortcut => HotkeyGesture.Parse("PrintScreen");

    public string SystemStatus => ReadSetting() switch
    {
        true => "Windows is set to use Print Screen for its own screen capture",
        false => "Windows is not set to use Print Screen",
        null => $"Windows has not recorded a Print Screen setting (build {Environment.OSVersion.Version.Build}), " +
                $"which counts as on from build {FirstBuildOnByDefault}",
    };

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
            // Ask the shell to re-read the keyboard settings. Windows may still only release the key after the
            // next sign-in, which is why the user is told so rather than promised an immediate result.
            Interop.NativeMethods.SendMessageTimeoutText(
                Interop.NativeMethods.HWND_BROADCAST, Interop.NativeMethods.WM_SETTINGCHANGE, 0, "Control Panel\\Keyboard",
                Interop.NativeMethods.SMTO_ABORTIFHUNG, 1000, out _);
            return true;
        }
        catch (Exception ex) when (ex is System.Security.SecurityException or UnauthorizedAccessException or IOException)
        {
            return false;
        }
    }
}

/// <summary>
/// The Screenshots known folder, which Win+Print Screen and Snipping Tool save to. Asking the shell instead of
/// appending a name to the pictures folder follows a folder that was moved, for example into OneDrive.
/// </summary>
public sealed class WindowsScreenshotFolder : ISystemScreenshotFolder
{
    private static readonly Guid Screenshots = new("b7bede81-df94-4682-a7d8-57a52620b86f");

    public unsafe string? Resolve()
    {
        var id = Screenshots;
        char* path = null;
        try
        {
            // Not verified: the folder is only created with the first screenshot.
            var result = Interop.NativeMethods.SHGetKnownFolderPath(&id, Interop.NativeMethods.KF_FLAG_DONT_VERIFY, 0, &path);
            return result >= 0 && path is not null && *path != '\0' ? new string(path) : null;
        }
        finally
        {
            // The shell asks for this even when the call failed; freeing null does nothing.
            Marshal.FreeCoTaskMem((nint)path);
        }
    }
}

public sealed class WindowsCapabilitiesService : IPlatformCapabilitiesService
{
    public PlatformCapabilities Current { get; } = Create(WindowsPrintScreenOverride.IsEnabled());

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
        .AddSingleton<IMonitorService, WindowsMonitorService>()
        .AddSingleton<WindowsWindowService>()
        .AddSingleton<IWindowEnumerationService>(sp => sp.GetRequiredService<WindowsWindowService>())
        .AddSingleton<IWindowCaptureService>(sp => sp.GetRequiredService<WindowsWindowService>())
        .AddSingleton<IGlobalHotkeyService, WindowsHotkeyService>()
        .AddSingleton<IAutoStartService, WindowsAutoStartService>()
        .AddSingleton<ISystemScreenshotFolder, WindowsScreenshotFolder>()
        .AddSingleton<ISystemShortcutOverride, WindowsPrintScreenOverride>()
        .AddSingleton<ITrayMenuPlacementService, WindowsTrayMenuPlacementService>();
}
